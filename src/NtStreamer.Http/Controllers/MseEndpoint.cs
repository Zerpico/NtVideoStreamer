using System.Net;
using System.Net.WebSockets;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Hosting;
using NtStreamer.Application.Delivery;
using NtStreamer.Application.Mse;
using NtStreamer.Core.Abstractions;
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
        IHostApplicationLifetime lifetime)
    {
        if (!context.WebSockets.IsWebSocketRequest)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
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

        var classification = catalog.Classify(channel, container);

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
            await MseEndpointShared.SendUnsupportedAsync(
                socket, classification.UnsupportedCodecs, container, shutdownCts.Token);
            await MseEndpointShared.CloseSocketAsync(socket);
            return;
        }

        MseMuxerSubscriber muxer;
        try
        {
            muxer = muxerRegistry.Acquire(channel, classification.Factory);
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
                socket, classification.UnsupportedCodecs, container, shutdownCts.Token);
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
            await MseEndpointShared.SendReadyAsync(
                socket, container, BuildMime(container, codecs), shutdownCts.Token);

            connectionMetrics = connectionRegistry.CreateConnection($"mse-{container}", remoteEndPoint);
            client = new MseWebSocketClient(socket, remoteEndPoint, connectionMetrics);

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
    private static string BuildMime(string container, string? codecs)
    {
        var baseType = string.Equals(container, "webm", StringComparison.OrdinalIgnoreCase)
            ? "video/webm"
            : "video/mp4";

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
