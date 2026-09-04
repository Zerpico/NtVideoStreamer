using System.Net;
using System.Net.WebSockets;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Hosting;
using NtStreamer.Application.Mse;
using NtStreamer.Core.Abstractions;
using NtStreamer.SDK.Models.Responses;
using NtStreamer.SDK.Serialization;
using NtStreamer.Telemetry.Abstractions;
using NtStreamer.Telemetry.Connection;

namespace NtStreamer.Http.Controllers;

/// <summary>
/// Browser MSE player endpoint: upgrades to WebSocket and streams fragmented MP4
/// (init segment once, then live fragments) produced by the channel's shared
/// <see cref="Fmp4MuxerSubscriber"/> — muxing happens once per channel regardless
/// of how many browser tabs are attached here.
/// </summary>
internal static class MseEndpoint
{
    private static readonly TimeSpan ProducerWaitTimeout = TimeSpan.FromSeconds(10);

    /// <summary>Сколько ждём ответный close-фрейм от клиента, прежде чем просто бросить сокет.</summary>
    private static readonly TimeSpan CloseHandshakeTimeout = TimeSpan.FromSeconds(2);

    internal static IEndpointRouteBuilder MapMse(this IEndpointRouteBuilder builder)
    {
        builder.MapGet("/mse/{path}", HandleAsync);
        return builder;
    }

    private static async Task HandleAsync(
        HttpContext context,
        string path,
        IChannelRegistry channelRegistry,
        Fmp4MuxerRegistry muxerRegistry,
        IConnectionRegistry connectionRegistry,
        IHostApplicationLifetime lifetime)
    {
        if (!context.WebSockets.IsWebSocketRequest)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        // RequestAborted при штатной остановке приложения НЕ срабатывает — сервер просто ждёт
        // завершения запроса. Для живого стрима это ожидание бесконечно (клиент не отключится сам),
        // поэтому явно подмешиваем ApplicationStopping, чтобы оборвать соединение со своей стороны.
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

        // Единственный достоверный для сервера случай — канал не содержит ни одного
        // трека, который сервер умеет муксить в fMP4. Тогда принимаем WS, шлём одно
        // управляющее сообщение и закрываем. «Браузер не умеет играть кодек» —
        // это уже определяет фронтенд (MediaSource.isTypeSupported).
        var unsupportedCodecs = CollectUnmuxableCodecs(channel, out bool hasMuxable);

        var remoteEndPoint = context.Connection.RemoteIpAddress != null
            ? $"{context.Connection.RemoteIpAddress}:{context.Connection.RemotePort}"
            : "unknown";

        using var socket = await context.WebSockets.AcceptWebSocketAsync();

        if (!hasMuxable)
        {
            await SendUnsupportedAsync(socket, unsupportedCodecs, shutdownCts.Token);
            await CloseSocketAsync(socket);
            return;
        }

        Fmp4MuxerSubscriber muxer;
        try
        {
            muxer = muxerRegistry.Acquire(channel);
        }
        catch (ObjectDisposedException)
        {
            // Канал выключили, пока мы дожидались продьюсера — подписаться уже не на что.
            await CloseSocketAsync(socket);
            return;
        }
        catch (ArgumentException)
        {
            // Гонка: треки исчезли между классификацией и Acquire. Не роняем соединение.
            await SendUnsupportedAsync(socket, unsupportedCodecs, shutdownCts.Token);
            await CloseSocketAsync(socket);
            return;
        }

        MseWebSocketClient? client = null;
        ConnectionMetrics? connectionMetrics = null;

        try
        {
            connectionMetrics = connectionRegistry.CreateConnection("mse", remoteEndPoint);
            client = new MseWebSocketClient(socket, remoteEndPoint, connectionMetrics);

            using var socketCts = CancellationTokenSource.CreateLinkedTokenSource(shutdownCts.Token, client.StopToken);

            // Единственный писатель в сокет — MseWebSocketClient (бинарный поток).
            // Никаких прямых socket.SendAsync здесь, иначе гонка ломает init-сегмент.
            muxer.AddClient(client);
            await ReceiveUntilClosedAsync(socket, socketCts.Token);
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

            await CloseSocketAsync(socket);
            // socket освобождается через `using` выше.
        }
    }

    /// <summary>
    /// Собирает имена видео/аудио-кодеков канала, которые сервер НЕ умеет муксить в fMP4,
    /// и заодно сообщает, есть ли хоть один муксабельный трек.
    /// </summary>
    private static IReadOnlyList<string> CollectUnmuxableCodecs(IMediaChannel channel, out bool hasMuxable)
    {
        hasMuxable = false;
        var unsupported = new List<string>();

        foreach (var track in channel.Tracks)
        {
            if (track.MediaType is not (Core.Models.MediaType.Video or Core.Models.MediaType.Audio))
                continue;

            if (MseCodecSupport.IsCodecPlayable(track.CodecType))
            {
                hasMuxable = true;
            }
            else
            {
                var name = track.CodecType.ToString();
                if (!unsupported.Contains(name))
                    unsupported.Add(name);
            }
        }

        return unsupported;
    }

    private static async Task SendUnsupportedAsync(WebSocket socket, IReadOnlyList<string> codecs, CancellationToken ct)
    {
        if (socket.State != WebSocketState.Open)
            return;

        // Типизированная SDK-модель + source-generated контекст: одна схема для сервера
        // и фронта, без reflection-based сериализации (она в приложении отключена).
        var dto = new MsePlaybackStatusResponse
        {
            Reason = codecs.Count > 0
                ? $"Сервер не поддерживает воспроизведение кодека {string.Join(", ", codecs)} через fMP4"
                : "Канал не содержит треков, воспроизводимых через fMP4",
            Codecs = codecs
        };

        var bytes = JsonSerializer.SerializeToUtf8Bytes(dto, NtStreamerJsonContext.Default.MsePlaybackStatusResponse);

        try
        {
            await socket.SendAsync(bytes, WebSocketMessageType.Text, endOfMessage: true, ct);
        }
        catch { /* соединение могло оборваться — не критично */ }
    }

    private static async Task CloseSocketAsync(WebSocket socket)
    {
        if (socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
        {
            using var closeCts = new CancellationTokenSource(CloseHandshakeTimeout);
            try
            {
                await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, null, closeCts.Token);
            }
            catch { /* ignore */ }
        }
    }

    /// <summary>
    /// Pumps the receive side purely to detect client-initiated close / socket death —
    /// the player never sends anything meaningful back. Also stops as soon as the muxer
    /// or the send loop tears the client down (<paramref name="stopToken"/>).
    /// </summary>
    private static async Task ReceiveUntilClosedAsync(WebSocket socket, CancellationToken stopToken)
    {
        var buffer = new byte[1024];
        try
        {
            while (socket.State == WebSocketState.Open && !stopToken.IsCancellationRequested)
            {
                var result = await socket.ReceiveAsync(buffer, stopToken);
                if (result.MessageType == WebSocketMessageType.Close)
                    break;
            }
        }
        catch (OperationCanceledException)
        {
            // stopped by client-side teardown (muxer closed / send failure)
        }
        catch (WebSocketException)
        {
            // client dropped without a clean close handshake
        }
    }
}
