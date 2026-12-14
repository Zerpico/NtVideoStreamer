using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NetCoreServer;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Abstractions.Telemetry;
using NtStreamer.Core.Configuration;
using NtStreamer.Infrastructure.Services;
using System.Net;
using System.Net.Sockets;

namespace NtStreamer.Rtsp;

/// <summary>
/// Hosted-сервис RTSP-сервера. Жизненный цикл вынесен в базовый <see cref="TcpProtocolServerService"/>
/// </summary>
public sealed class RtspServerService : TcpProtocolServerService
{
    private const int DefaultRtspPort = 554;

    private readonly RtspServer _server;

    public override string ProtocolName => "RTSP";

    public RtspServerService(IOptions<ServerConfig> config, IChannelRegistry channelRegistry, IMetricsSink metricsSink, ILoggerFactory loggerFactory)
        : base(ResolvePort(config), loggerFactory.CreateLogger<RtspServerService>())
    {
        _server = new RtspServer(IPAddress.Any, Port, channelRegistry, metricsSink, loggerFactory);
    }

    private static int ResolvePort(IOptions<ServerConfig> config)
    {
        int port = config.Value.Rtsp?.Port ?? 0;
        return port > 0 ? port : DefaultRtspPort;
    }

    protected override bool StartListening() => _server.Start();

    protected override void StopListening() => _server.Dispose();
}

public class RtspServer : TcpServer
{
    private readonly ILoggerFactory _loggerFactory;
    private readonly IChannelRegistry _channelRegistry;
    private readonly IMetricsSink _metricsSink;
    private readonly ILogger _logger;

    public RtspServer(IPAddress address, int port, IChannelRegistry channelRegistry, IMetricsSink metricsSink, ILoggerFactory loggerFactory) : base(ResolveAddress(address), port)
    {
        if (IsAnyAddress(address))
            OptionDualMode = true;

        _loggerFactory = loggerFactory;
        _logger = loggerFactory.CreateLogger<RtspServer>();
        _channelRegistry = channelRegistry;
        _metricsSink = metricsSink;
    }

    private static bool IsAnyAddress(IPAddress address) =>
        address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any);

    private static IPAddress ResolveAddress(IPAddress address) =>
        IsAnyAddress(address) ? IPAddress.IPv6Any : address;

    protected override TcpSession CreateSession()
    {
        return new Session.RtspSession(this, _channelRegistry, _metricsSink, _loggerFactory.CreateLogger<Session.RtspSession>());
    }

    protected override void OnError(SocketError error)
    {
        _logger.LogWarning($"RTSP server caught an error with code {error}");
    }

    protected override void OnStarted()
    {
        var host = IPAddress.TryParse(Address, out var ip) && ip.AddressFamily == AddressFamily.InterNetworkV6
            ? $"[{Address}]"
            : Address;
        _logger.LogInformation("RTSP listening on {protocol}://{ip}:{port}", "rtsp", host, Port);
    }
}
