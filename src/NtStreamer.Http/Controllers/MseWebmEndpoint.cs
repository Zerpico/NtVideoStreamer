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
/// Browser MSE endpoint для WebM: апгрейд в WebSocket и стриминг WebM (init-сегмент один
/// раз, затем Cluster'ы) от общего на канал <see cref="WebMMuxerSubscriber"/>. Аналог
/// <see cref="MseEndpoint"/>, но для VP8/VP9 (+Opus/Vorbis), которые в браузере играют
/// только через WebM.
/// </summary>
internal static class MseWebmEndpoint
{
    private static readonly TimeSpan ProducerWaitTimeout = TimeSpan.FromSeconds(10);

    internal static IEndpointRouteBuilder MapMseWebm(this IEndpointRouteBuilder builder)
    {
        builder.MapGet("/mse-webm/{path}", HandleAsync);
        return builder;
    }

    private static async Task HandleAsync(
        HttpContext context,
        string path,
        IChannelRegistry channelRegistry,
        WebMMuxerRegistry muxerRegistry,
        IConnectionRegistry connectionRegistry,
        IHostApplicationLifetime lifetime)
    {
        if (!context.WebSockets.IsWebSocketRequest)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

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

        // Сервер не умеет муксить кодеки канала в WebM — принимаем WS, сообщаем и закрываем.
        var unsupportedCodecs = CollectUnmuxableCodecs(channel, out bool hasMuxable);

        var remoteEndPoint = context.Connection.RemoteIpAddress != null
            ? $"{context.Connection.RemoteIpAddress}:{context.Connection.RemotePort}"
            : "unknown";

        using var socket = await context.WebSockets.AcceptWebSocketAsync();

        if (!hasMuxable)
        {
            await MseEndpointShared.SendUnsupportedAsync(socket, unsupportedCodecs, "WebM", shutdownCts.Token);
            await MseEndpointShared.CloseSocketAsync(socket);
            return;
        }

        WebMMuxerSubscriber muxer;
        try
        {
            muxer = muxerRegistry.Acquire(channel);
        }
        catch (ObjectDisposedException)
        {
            await MseEndpointShared.CloseSocketAsync(socket);
            return;
        }
        catch (ArgumentException)
        {
            await MseEndpointShared.SendUnsupportedAsync(socket, unsupportedCodecs, "WebM", shutdownCts.Token);
            await MseEndpointShared.CloseSocketAsync(socket);
            return;
        }

        MseWebSocketClient? client = null;
        ConnectionMetrics? connectionMetrics = null;

        try
        {
            connectionMetrics = connectionRegistry.CreateConnection("mse-webm", remoteEndPoint);
            client = new MseWebSocketClient(socket, remoteEndPoint, connectionMetrics);

            using var socketCts = CancellationTokenSource.CreateLinkedTokenSource(shutdownCts.Token, client.StopToken);

            // Единственный писатель в сокет — MseWebSocketClient (бинарный поток).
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
        }
    }

    private static IReadOnlyList<string> CollectUnmuxableCodecs(IMediaChannel channel, out bool hasMuxable)
    {
        hasMuxable = false;
        var unsupported = new List<string>();

        foreach (var track in channel.Tracks)
        {
            if (track.MediaType is not (Core.Models.MediaType.Video or Core.Models.MediaType.Audio))
                continue;

            if (WebmCodecSupport.IsCodecPlayable(track.CodecType))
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
}
