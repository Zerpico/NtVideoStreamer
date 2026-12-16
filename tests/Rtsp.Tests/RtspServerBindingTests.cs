using System.Net;
using System.Net.Sockets;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Abstractions.Telemetry;
using NtStreamer.Rtsp;

namespace NtStreamer.Rtsp.Tests;

public class RtspServerBindingTests
{
    [Fact]
    public async Task ServerWithAnyAddress_AcceptsIpv4AndIpv6()
    {
        if (!Socket.OSSupportsIPv6)
            return;

        var port = FreeTcpPort();
        using var server = new RtspServer(IPAddress.Any, port, new FakeRegistry(), new NullMetricsSink(),
            NullLoggerFactory.Instance);
        server.Start().Should().BeTrue();

        await ConnectAsync(IPAddress.Loopback, port);
        await ConnectAsync(IPAddress.IPv6Loopback, port);
    }

    private static async Task ConnectAsync(IPAddress address, int port)
    {
        using var client = new TcpClient(address.AddressFamily);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        await client.ConnectAsync(address, port, cts.Token);
        client.Connected.Should().BeTrue();
    }

    private static int FreeTcpPort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private sealed class FakeRegistry : IChannelRegistry
    {
        public event Action<string>? ChannelRemoved
        {
            add { }
            remove { }
        }

        public IMediaChannel? TryGetChannel(string path) => null;

        public Task<IMediaChannel> WaitForProducerAsync(string path, TimeSpan timeout, CancellationToken cancellationToken)
            => throw new NotSupportedException();
    }

    private sealed class NullMetricsSink : IMetricsSink
    {
        public void Record<T>(T evt) where T : struct, IMetricEvent
        {
        }
    }
}
