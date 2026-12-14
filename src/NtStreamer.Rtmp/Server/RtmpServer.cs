using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NetCoreServer;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Abstractions.Telemetry;
using NtStreamer.Core.Configuration;
using NtStreamer.Infrastructure.Services;

namespace NtStreamer.Rtmp;

/// <summary>Hosted-сервис RTMP-сервера: жизненный цикл в <see cref="TcpProtocolServerService"/>.</summary>
public sealed class RtmpServerService : TcpProtocolServerService
{
    private const int DefaultRtmpPort = 1935;

    private readonly RtmpServer _server;

    public override string ProtocolName => "RTMP";

    public RtmpServerService(IOptions<ServerConfig> config, IChannelRegistry channelRegistry,
        IMetricsSink metricsSink, ILoggerFactory loggerFactory)
        : base(ResolvePort(config), loggerFactory.CreateLogger<RtmpServerService>())
    {
        _server = new RtmpServer(IPAddress.Any, Port, channelRegistry, metricsSink, loggerFactory);
    }

    private static int ResolvePort(IOptions<ServerConfig> config)
    {
        var port = config.Value.Rtmp?.Port ?? 0;
        return port > 0 ? port : DefaultRtmpPort;
    }

    protected override bool StartListening() => _server.Start();

    protected override void StopListening() => _server.Dispose();
}

public sealed class RtmpServer : TcpServer
{
    private readonly ILoggerFactory _loggerFactory;
    private readonly IChannelRegistry _channelRegistry;
    private readonly IMetricsSink _metricsSink;
    private readonly ILogger _logger;

    public RtmpServer(IPAddress address, int port, IChannelRegistry channelRegistry, IMetricsSink metricsSink,
        ILoggerFactory loggerFactory) : base(ResolveAddress(address), port)
    {
        if (IsAnyAddress(address))
            OptionDualMode = true;

        _loggerFactory = loggerFactory;
        _logger = loggerFactory.CreateLogger<RtmpServer>();
        _channelRegistry = channelRegistry;
        _metricsSink = metricsSink;
    }

    private static bool IsAnyAddress(IPAddress address) =>
        address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any);

    private static IPAddress ResolveAddress(IPAddress address) =>
        IsAnyAddress(address) ? IPAddress.IPv6Any : address;

    protected override TcpSession CreateSession() =>
        new Session.RtmpSession(this, _channelRegistry, _metricsSink, _loggerFactory.CreateLogger<Session.RtmpSession>());

    protected override void OnError(SocketError error)
    {
        _logger.LogWarning("RTMP server caught an error: {Error}", error);
    }

    protected override void OnStarted()
    {
        var host = IPAddress.TryParse(Address, out var ip) && ip.AddressFamily == AddressFamily.InterNetworkV6
            ? $"[{Address}]"
            : Address;
        _logger.LogInformation("RTMP listening on {Protocol}://{Host}:{Port}", "rtmp", host, Port);
    }
}
