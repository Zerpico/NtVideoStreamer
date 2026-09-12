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
using NtStreamer.Telemetry.Abstractions;
using NtStreamer.Telemetry.Connection;

namespace NtStreamer.Http.Controllers;

/// <summary>
/// Единый MSE-эндпоинт: апгрейд в WebSocket и стриминг выбранного контейнера
/// (init-сегмент один раз, затем фрагменты/кластеры) от общего на канал
/// <see cref="MseMuxerSubscriber"/>.
///
/// Эндпоинт не знает ни одного кодека: контейнер приходит в маршруте, а всё сопоставление
/// «кодеки канала ↔ возможности сервера» делает <see cref="IStreamDeliveryCatalog"/>.
/// </summary>
internal static class MseEndpoint
{
    private static readonly TimeSpan ProducerWaitTimeout = TimeSpan.FromSeconds(10);

    // Пока не разобрана конфигурация треков (SPS у транскодера), codec-строка неизвестна
    // и MIME деградирует до «голого» video/mp4 — часть браузеров такой не принимает.
    // Ждём её ограниченное время перед ready; не дождалась — шлём как есть.
    private static readonly TimeSpan CodecStringWait = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan CodecStringPollInterval = TimeSpan.FromMilliseconds(100);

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
        IConnectionRegistry connectionRegistry,
        IHostApplicationLifetime lifetime,
        ILoggerFactory loggerFactory)
    {
        if (!context.WebSockets.IsWebSocketRequest)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        var logger = loggerFactory.CreateLogger("NtStreamer.Http.MseEndpoint");

        // Контейнер приходит строкой из маршрута — приводим к enum один раз.
        if (!Enum.TryParse<StreamContainer>(container, ignoreCase: true, out var containerKind))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        // RequestAborted при штатной остановке приложения НЕ срабатывает — сервер просто ждёт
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

        // ?tracks=0,1 / video / audio / all — какой набор треков муксить. Без параметра — все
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

        // Неизвестный контейнер — это ошибка запроса, а не состояние канала.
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
            await MseEndpointShared.SendUnsupportedAsync(
                socket, classification.UnsupportedCodecs, containerKind, shutdownCts.Token);
            await MseEndpointShared.CloseSocketAsync(socket);
            return;
        }

        MseMuxerSubscriber muxer;
        try
        {
            muxer = muxerRegistry.Acquire(channel, classification.Factory, classification.TrackIndices);
        }
        catch (ObjectDisposedException)
        {
            // Канал выключили, пока мы дожидались продьюсера — подписаться уже не на что.
            await MseEndpointShared.CloseSocketAsync(socket);
            return;
        }
        catch (ArgumentException)
        {
            // Гонка: треки исчезли между классификацией и Acquire. Не роняем соединение.
            await MseEndpointShared.SendUnsupportedAsync(
                socket, classification.UnsupportedCodecs, containerKind, shutdownCts.Token);
            await MseEndpointShared.CloseSocketAsync(socket);
            return;
        }

        MseWebSocketClient? client = null;
        ConnectionMetrics? connectionMetrics = null;

        try
        {
            // ready-сообщение с точным MIME: клиенту не нужно разбирать init-сегмент.
            // Шлём ДО AddClient — пока писателя в сокет ещё нет, гонки не будет.
            var codecs = await WaitForCodecStringAsync(muxer, shutdownCts.Token);
            var mime = BuildMime(containerKind, codecs);

            // Муксер мог отдать меньше кодеков, чем выбрано (напр. трек не инициализировался) —
            // это и есть «иногда подписка только на видео/аудио».
            var codecCount = string.IsNullOrEmpty(codecs) ? 0 : codecs.Split(',').Length;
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

            await MseEndpointShared.SendReadyAsync(
                socket, containerKind, mime, muxer.SelectionKey, shutdownCts.Token);

            connectionMetrics = connectionRegistry.CreateConnection($"mse-{container}", remoteEndPoint);
            client = new MseWebSocketClient(
                socket, remoteEndPoint, connectionMetrics,
                variantLabel: $"mse-{container}:{muxer.SelectionKey}");

            using var socketCts = CancellationTokenSource.CreateLinkedTokenSource(shutdownCts.Token, client.StopToken);

            // Дальше единственный писатель в сокет — MseWebSocketClient (бинарный поток).
            muxer.AddClient(client);
            await MseEndpointShared.ReceiveUntilClosedAsync(socket, socketCts.Token);
        }
        finally
        {
            if (client != null)
            {
                muxer.RemoveClient(client);
                client.Stop();
            }

            muxerRegistry.Release(decodedPath, muxer);
            if (connectionMetrics != null)
                connectionRegistry.RemoveConnection(connectionMetrics.ConnectionId);

            await MseEndpointShared.CloseSocketAsync(socket);
            // socket освобождается через `using` выше.
        }
    }

    /// <summary>MIME для MediaSource по контейнеру и codec-строке муксера.</summary>
    private static string BuildMime(StreamContainer container, string? codecs)
    {
        var baseType = StreamCodecCatalog.MimeType(container);

        return string.IsNullOrEmpty(codecs) ? baseType : $"{baseType}; codecs=\"{codecs}\"";
    }

    /// <summary>
    /// Короткий ожидание codec-строки муксера: у живых каналов конфигурация трека
    /// появляется в первые пакеты. Отмена или таймаут — возвращаем что есть (может быть null).
    /// </summary>
    private static async Task<string?> WaitForCodecStringAsync(
        MseMuxerSubscriber muxer, CancellationToken ct)
    {
        var codecs = muxer.TryGetCodecString();
        var deadline = DateTime.UtcNow + CodecStringWait;

        while (codecs is null && DateTime.UtcNow < deadline)
        {
            try
            {
                await Task.Delay(CodecStringPollInterval, ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            codecs = muxer.TryGetCodecString();
        }

        return codecs;
    }
}
