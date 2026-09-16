using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NetCoreServer;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Configuration;
using NtStreamer.Infrastructure.Services;
using NtStreamer.Telemetry.Abstractions;
using System.Net;
using System.Net.Sockets;

namespace NtStreamer.Rtsp;

/// <summary>
/// Hosted-сервис RTSP-сервера. Жизненный цикл (LongRunning-поток, задержка старта,
/// корректная остановка) вынесен в <see cref="TcpProtocolServerService"/>; здесь —
/// только RTSP-специфика: чтение порта из конфига и создание <see cref="RtspServer"/>.
/// </summary>
public sealed class RtspServerService : TcpProtocolServerService
{
    private const int DefaultRtspPort = 554;

    private readonly RtspServer _server;

    public override string ProtocolName => "RTSP";

    public RtspServerService(IOptions<ServerConfig> config, IChannelRegistry channelRegistry, IConnectionRegistry connectionRegistry, ILoggerFactory loggerFactory)
        : base(ResolvePort(config), loggerFactory.CreateLogger<RtspServerService>())
    {
        _server = new RtspServer(IPAddress.Any, Port, channelRegistry, connectionRegistry, loggerFactory);
    }

    private static int ResolvePort(IOptions<ServerConfig> config)
    {
        int port = config.Value.Rtsp?.Port ?? 0;
        return port > 0 ? port : DefaultRtspPort;
    }

    protected override void StartListening() => _server.Start();

    protected override void StopListening() => _server.Dispose();
}

public class RtspServer : TcpServer
{
    private readonly ILoggerFactory _loggerFactory;
    private readonly IChannelRegistry _channelRegistry;
    private readonly IConnectionRegistry _connectionRegistry;
    private readonly ILogger _logger;

    public RtspServer(IPAddress address, int port, IChannelRegistry channelRegistry, IConnectionRegistry connectionRegistry, ILoggerFactory loggerFactory) : base(address, port)
    {
        _loggerFactory = loggerFactory;
        _logger = loggerFactory.CreateLogger<RtspServer>();
        _channelRegistry = channelRegistry;
        _connectionRegistry = connectionRegistry;
    }

    protected override TcpSession CreateSession()
    {
        return new Session.RtspSession(this, _channelRegistry, _connectionRegistry, _loggerFactory.CreateLogger<Session.RtspSession>());
    }

    protected override void OnError(SocketError error)
    {
        _logger.LogWarning($"RTSP server caught an error with code {error}");
    }

    protected override void OnStarted()
    {
        _logger.LogInformation("RTSP listening on {protocol}://{ip}:{port}", "rtsp", Address, Port);
    }
}
