using System.Net;
using System.Net.WebSockets;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Hosting;
using NtStreamer.Application.Mse;
using NtStreamer.Core.Abstractions;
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

        Fmp4MuxerSubscriber muxer;
        try
        {
            muxer = muxerRegistry.Acquire(channel);
        }
        catch (ObjectDisposedException)
        {
            // Канал выключили, пока мы дожидались продьюсера — подписаться уже не на что.
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        WebSocket? socket = null;
        MseWebSocketClient? client = null;
        ConnectionMetrics? connectionMetrics = null;

        try
        {
            var remoteEndPoint = context.Connection.RemoteIpAddress != null
                ? $"{context.Connection.RemoteIpAddress}:{context.Connection.RemotePort}"
                : "unknown";

            socket = await context.WebSockets.AcceptWebSocketAsync();
            connectionMetrics = connectionRegistry.CreateConnection("mse", remoteEndPoint);
            client = new MseWebSocketClient(socket, remoteEndPoint, connectionMetrics);

            using var socketCts = CancellationTokenSource.CreateLinkedTokenSource(shutdownCts.Token, client.StopToken);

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

            if (socket != null)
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
                socket.Dispose();
            }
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
