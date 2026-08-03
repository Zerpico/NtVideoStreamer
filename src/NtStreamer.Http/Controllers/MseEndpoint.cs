using System.Net.WebSockets;
using Asp.Versioning.Builder;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NtStreamer.Application.Mse;
using NtStreamer.Core.Abstractions;
using NtStreamer.Telemetry.Connection;

namespace NtStreamer.Http.Controllers;

internal static class MseEndpoint
{
    internal static IEndpointRouteBuilder MapMse(this IEndpointRouteBuilder builder, ApiVersionSet versionSet)
    {
        builder.Map("/mse/{**path}", async (HttpContext context, string path, IChannelRegistry channelRegistry,
         IFmp4MediaSourceRegistry mseRegistry, ConnectionRegistry connectionRegistry,
         ILoggerFactory loggerFactory, IHostApplicationLifetime hostApplicationLifetime) =>
        {
            var logger = loggerFactory.CreateLogger("NtStreamer.Http.MseEndpoint");
            if (!context.WebSockets.IsWebSocketRequest)
            {
                context.Response.StatusCode = 400;
                return;
            }

            logger.LogInformation("MSE WebSocket connection for channel: {Path}", path);

            var channel = channelRegistry.TryGetChannel(path);
            if (channel == null)
            {
                logger.LogWarning("Channel not found: {Path}", path);
                context.Response.StatusCode = 404;
                return;
            }

            var fmp4Source = mseRegistry.GetOrCreate(path, channel);
            if (fmp4Source == null)
            {
                logger.LogError("Failed to create Fmp4MediaSource for channel: {Path}", path);
                context.Response.StatusCode = 500;
                return;
            }

            using var webSocket = await context.WebSockets.AcceptWebSocketAsync();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, hostApplicationLifetime.ApplicationStopping);

            var clientId = $"mse-client-{Guid.NewGuid():N}";
            var connectionId = $"mse:{clientId}";
            var connectionMetrics = connectionRegistry.CreateConnection("mse", connectionId);
            var client = fmp4Source.CreateClient(clientId, connectionId, webSocket, connectionMetrics, logger);

            try
            {
                var buffer = new byte[4096];
                while (webSocket.State == WebSocketState.Open)
                {
                    var result = await webSocket.ReceiveAsync(buffer, context.RequestAborted);
                    if (result.MessageType == WebSocketMessageType.Close)
                    {
                        break;
                    }
                }
            }
            catch (WebSocketException ex)
            {
                logger.LogWarning(ex, "WebSocket error for client {ClientId}", clientId);
            }
            catch (OperationCanceledException)
            {
            }
            finally
            {
                fmp4Source.RemoveClient(clientId);
                connectionRegistry.RemoveConnection(connectionId);

                if (webSocket.State == WebSocketState.Open)
                {
                    await webSocket.CloseAsync(WebSocketCloseStatus.NormalClosure, "Closing", CancellationToken.None);
                }

                logger.LogInformation("MSE client {ClientId} disconnected. Segments: {Segments}, Bytes: {Bytes}",
                    clientId, client.SegmentsSent, client.BytesSent);
            }
        });

        return builder;
    }
}
