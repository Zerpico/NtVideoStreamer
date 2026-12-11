using System.Net;
using System.Net.WebSockets;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NtStreamer.Application.Delivery;
using NtStreamer.Application.Mse;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Models;
using NtStreamer.Core.Abstractions.Telemetry;
using NtStreamer.Core.Models.Delivery;

namespace NtStreamer.Http.Controllers;

/// <summary>
/// Единый MSE-эндпоинт: WebSocket-апгрейд и стриминг контейнера (init-сегмент один раз,
/// дальше фрагменты) от общего на канал MseMuxerSubscriber.
/// Кодеки эндпоинт не знает: контейнер в маршруте, а сопоставление "кодеки канала -
/// возможности сервера" делает IStreamDeliveryCatalog.
/// </summary>
internal static class MseEndpoint
{
    private static readonly TimeSpan ProducerWaitTimeout = TimeSpan.FromSeconds(10);

    // Пока не разобрана конфигурация треков (SPS у транскодера), codec-строка неизвестна
    // и MIME деградирует до "голого" video/mp4 - часть браузеров такой не принимает.
    // Ждём её ограниченное время перед ready; не дождалась - шлём как есть.
    private static readonly TimeSpan CodecStringWait = TimeSpan.FromSeconds(2);

    internal static IEndpointRouteBuilder MapMse(this IEndpointRouteBuilder builder)
    {
        builder.MapGet("/mse/{container}/{path}", HandleAsync);
        return builder;
    }

    private static async Task HandleAsync(
        HttpContext context,
        string container,
        string path,
        IChannelRegistry channelRegistry,
        IStreamDeliveryCatalog catalog,
        MseMuxerRegistry muxerRegistry,
        IMetricsSink metricsSink,
        IHostApplicationLifetime lifetime,
        ILoggerFactory loggerFactory)
    {
        if (!context.WebSockets.IsWebSocketRequest)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        var logger = loggerFactory.CreateLogger("NtStreamer.Http.MseEndpoint");

        // Контейнер приходит строкой из маршрута - приводим к enum один раз.
        if (!Enum.TryParse<StreamContainer>(container, ignoreCase: true, out var containerKind)
            || !Enum.IsDefined(containerKind)
            || int.TryParse(container, out _))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        // RequestAborted при штатной остановке приложения НЕ срабатывает - сервер просто ждёт
        // завершения запроса. Для живого стрима это ожидание бесконечно, поэтому явно
        // подмешиваем ApplicationStopping, чтобы оборвать соединение со своей стороны.
        using var shutdownCts = CancellationTokenSource.CreateLinkedTokenSource(
            context.RequestAborted, lifetime.ApplicationStopping);

        var decodedPath = WebUtility.UrlDecode(path);

        IMediaChannel channel;
        try
        {
            channel = await channelRegistry.WaitForProducerAsync(decodedPath, ProducerWaitTimeout, shutdownCts.Token);
        }
        catch (OperationCanceledException)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }
        catch (InvalidOperationException)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        // ?tracks=0,1 / video / audio / all - какой набор треков муксить. Без параметра - все
        // доставляемые (обратная совместимость). Один и тот же нормализованный набор делят
        // все клиенты: реестр вернёт уже существующий муксер.
        TrackSelection? selection = null;
        var tracksQuery = context.Request.Query["tracks"].ToString();
        if (!string.IsNullOrWhiteSpace(tracksQuery))
        {
            if (!TrackSelection.TryParse(tracksQuery, channel.Tracks, out var parsed, out var error))
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                await context.Response.WriteAsync(error ?? "Некорректный выбор треков.");
                return;
            }

            selection = parsed;
        }

        var classification = catalog.Classify(channel, containerKind, selection);

        logger.LogDebug(
            "MSE classify '{Path}' [{Container}]: requested={Selection} deliverable={HasDeliverable} tracks=[{Tracks}] unsupported=[{Unsupported}]",
            decodedPath, container, selection?.Key ?? "(all)", classification.HasDeliverable,
            string.Join(',', classification.TrackIndices), string.Join(',', classification.UnsupportedCodecs));

        // Неизвестный контейнер - это ошибка запроса, а не состояние канала.
        if (classification.Factory is null)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        var remoteEndPoint = context.Connection.RemoteIpAddress != null
            ? $"{context.Connection.RemoteIpAddress}:{context.Connection.RemotePort}"
            : "unknown";

        using var socket = await context.WebSockets.AcceptWebSocketAsync();

        if (!classification.HasDeliverable)
        {
            logger.LogDebug(
                "MSE unsupported '{Path}' [{Container}] selection={Selection} unsupported=[{Unsupported}]",
                decodedPath, container, selection?.Key ?? "(all)", string.Join(',', classification.UnsupportedCodecs));
            await MseEndpointHelpers.SendUnsupportedAsync(
                socket, classification.UnsupportedCodecs, containerKind, shutdownCts.Token);
            await MseEndpointHelpers.CloseSocketAsync(socket);
            return;
        }

        MseMuxerSubscriber muxer;
        try
        {
            muxer = muxerRegistry.Acquire(channel, classification.Factory, classification.TrackIndices);
        }
        catch (ObjectDisposedException)
        {
            // Канал выключили, пока мы дожидались продьюсера - подписаться уже не на что.
            await MseEndpointHelpers.CloseSocketAsync(socket);
            return;
        }
        catch (ArgumentException)
        {
            // Гонка: треки исчезли между классификацией и Acquire. Не роняем соединение.
            await MseEndpointHelpers.SendUnsupportedAsync(
                socket, classification.UnsupportedCodecs, containerKind, shutdownCts.Token);
            await MseEndpointHelpers.CloseSocketAsync(socket);
            return;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Муксер может не разобрать конкретный поток (например, SPS/параметры,
            // которые не понимает текущая библиотека). Это не 500: клиенту нужен
            // внятный отказ, а не оборванный WebSocket.
            logger.LogError(ex, "MSE muxer initialization failed for '{Path}' [{Container}]", decodedPath, container);
            try
            {
                await MseEndpointHelpers.SendUnsupportedAsync(
                    socket, classification.UnsupportedCodecs, containerKind, shutdownCts.Token,
                    "Не удалось подготовить поток: сервер не смог разобрать параметры кодека.");
                await MseEndpointHelpers.CloseSocketAsync(socket);
            }
            catch (Exception notifyException)
            {
                logger.LogWarning(notifyException, "Failed to notify MSE client about muxer failure for '{Path}'",
                    decodedPath);
            }

            return;
        }

        MseWebSocketClient? client = null;
        ConnectionMetricsReporter? connection = null;

        try
        {
            // ready-сообщение с точным MIME: клиенту не нужно разбирать init-сегмент.
            // Шлём ДО AddClient - пока писателя в сокет ещё нет, гонки не будет.
            var codecs = await muxer.WaitForCodecStringAsync(CodecStringWait, shutdownCts.Token);

            // MIME без codecs браузер не примет (для video/mp4 codecs обязателен), а клиент после
            // ready уже не сможет восстановиться. Поэтому честный отказ вместо нерабочего MIME:
            // клиент выберет другой набор треков.
            if (string.IsNullOrEmpty(codecs))
            {
                logger.LogWarning(
                    "MSE '{Path}' [{Container}] selection={Selection}: codecs are not ready after {Timeout}; refusing the stream",
                    decodedPath, container, muxer.SelectionKey, CodecStringWait);
                await MseEndpointHelpers.SendUnsupportedAsync(
                    socket, classification.UnsupportedCodecs, containerKind, shutdownCts.Token,
                    "Сервер не успел определить кодеки потока. Попробуйте другой набор треков.");
                await MseEndpointHelpers.CloseSocketAsync(socket);
                return;
            }

            var mime = BuildMime(containerKind, codecs);

            // Муксер мог отдать меньше кодеков, чем выбрано: часть выбранных треков не видео/аудио.
            var codecCount = codecs.Split(',').Length;
            if (codecCount < classification.TrackIndices.Count)
            {
                logger.LogDebug(
                    "MSE ready '{Path}' [{Container}] selection={Selection}: mime='{Mime}' has {CodecCount} codec(s) < {TrackCount} selected track(s)",
                    decodedPath, container, muxer.SelectionKey, mime, codecCount, classification.TrackIndices.Count);
            }
            else
            {
                logger.LogDebug(
                    "MSE ready '{Path}' [{Container}] selection={Selection} mime='{Mime}'",
                    decodedPath, container, muxer.SelectionKey, mime);
            }

            await MseEndpointHelpers.SendReadyAsync(
                socket, containerKind, mime, muxer.SelectionKey, shutdownCts.Token);

            connection = new ConnectionMetricsReporter(metricsSink, Guid.NewGuid().ToString());
            connection.Opened(StreamTransport.Ws, remoteEndPoint);
            client = new MseWebSocketClient(
                socket, remoteEndPoint, connection,
                variantLabel: $"mse-{container}:{muxer.SelectionKey}");

            using var socketCts = CancellationTokenSource.CreateLinkedTokenSource(shutdownCts.Token, client.StopToken);

            // Дальше единственный писатель в сокет - MseWebSocketClient (бинарный поток).
            if (!muxer.AddClient(client))
            {
                // Канал/муксер закрылись между Acquire и подпиской - держать сокет незачем.
                client.Stop();
                return;
            }

            await MseEndpointHelpers.ReceiveUntilClosedAsync(socket, connection, socketCts.Token);
        }
        finally
        {
            if (client != null)
            {
                muxer.RemoveClient(client);
                // Дожидаемся writer'а, иначе сокет закроется под активным SendAsync.
                await client.StopAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            }

            muxerRegistry.Release(decodedPath, muxer);
            connection?.Closed();

            await MseEndpointHelpers.CloseSocketAsync(socket);
            // socket освобождается через `using` выше.
        }
    }

    /// <summary>MIME для MediaSource по контейнеру и codec-строке муксера.</summary>
    private static string BuildMime(StreamContainer container, string? codecs)
    {
        var baseType = StreamCodecCatalog.MimeType(container);

        return string.IsNullOrEmpty(codecs) ? baseType : $"{baseType}; codecs=\"{codecs}\"";
    }

}
