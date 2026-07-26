using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Configuration;
using NtStreamer.Telemetry.Connection;
using NtStreamer.WebRtc.Signaling;

namespace NtStreamer.WebRtc.Server;

public class WebRtcSignalingService : IHostedService
{
    private readonly IChannelRegistry _channelRegistry;
    private readonly ConnectionRegistry _connectionRegistry;
    private readonly WebRtcConfig _config;
    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger<WebRtcSignalingService> _logger;

    public WebRtcSignalingService(
        IChannelRegistry channelRegistry,
        ConnectionRegistry connectionRegistry,
        IOptions<WebRtcConfig> config,
        ILoggerFactory loggerFactory)
    {
        _channelRegistry = channelRegistry;
        _connectionRegistry = connectionRegistry;
        _config = config.Value;
        _loggerFactory = loggerFactory;
        _logger = loggerFactory.CreateLogger<WebRtcSignalingService>();
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation("WebRTC signaling service started (UDP ports {Min}-{Max})",
            _config.MinUdpPort, _config.MaxUdpPort);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation("WebRTC signaling service stopped");
        return Task.CompletedTask;
    }

    public WebSocketSignalingHandler CreateHandler()
    {
        return new WebSocketSignalingHandler(
            _channelRegistry,
            _connectionRegistry,
            _config.MinUdpPort,
            _config.MaxUdpPort,
            _loggerFactory);
    }
}

public static class WebRtcEndpointExtensions
{
    public static IEndpointRouteBuilder MapWebRtcSignaling(this IEndpointRouteBuilder endpoints)
    {
        endpoints.Map("/ws/webrtc/{**path}", async (HttpContext context, string path) =>
        {
            var logger = context.RequestServices.GetRequiredService<ILoggerFactory>()
                .CreateLogger("WebRtc.Endpoint");
            
            logger.LogInformation("WebSocket request received for path: {Path}", path);
            
            if (!context.WebSockets.IsWebSocketRequest)
            {
                logger.LogWarning("Request is not a WebSocket request");
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                await context.Response.WriteAsync("WebSocket connection required");
                return;
            }

            var decodedPath = Uri.UnescapeDataString(path);
            logger.LogInformation("Decoded path: {DecodedPath}", decodedPath);

            var signalingService = context.RequestServices.GetRequiredService<WebRtcSignalingService>();
            var handler = signalingService.CreateHandler();

            using var webSocket = await context.WebSockets.AcceptWebSocketAsync();
            logger.LogInformation("WebSocket accepted, starting handler");
            
            await handler.ProcessConnectionAsync(webSocket, decodedPath, context.RequestAborted);
            
            logger.LogInformation("WebSocket handler completed");
        });

        return endpoints;
    }
}
