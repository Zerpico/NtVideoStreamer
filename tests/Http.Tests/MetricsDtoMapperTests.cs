using FluentAssertions;
using NtStreamer.Core.Models;
using NtStreamer.Http.Mappers;
using NtStreamer.SDK.Models;
using NtStreamer.Telemetry.Abstractions;
using NtStreamer.Telemetry.Metrics;
using CoreTransport = NtStreamer.Core.Models.Delivery.StreamTransport;
using SdkTransport = NtStreamer.SDK.Models.StreamTransport;

namespace NtStreamer.Http.Tests;

public class MetricsDtoMapperTests
{
    [Fact]
    public void ChannelMetrics_ExcludeSubscriberDetailsWhenNotRequested()
    {
        var channel = new FakeChannelMetricsSnapshot("cam")
        {
            Subscribers = [new SubscriberSnapshot { SubscriberId = "viewer", ConnectionId = "connection" }]
        };
        var catalog = new FakeCatalog(channel,
            new FakeConnectionMetricsSnapshot("connection", CoreTransport.Http));

        var response = MetricsDtoMapper.ToChannelMetrics(channel, catalog, includeSubscribers: false);

        response.Subscribers.Should().BeEmpty();
        response.SubscribersByProtocol.Should().ContainKey(SdkTransport.Http).WhoseValue.Should().Be(1);
    }

    [Fact]
    public void ChannelMetrics_ExcludeSubscriberDetailsByDefault()
    {
        var channel = new FakeChannelMetricsSnapshot("cam")
        {
            Subscribers = [new SubscriberSnapshot { SubscriberId = "viewer", ConnectionId = "connection" }]
        };
        var catalog = new FakeCatalog(channel,
            new FakeConnectionMetricsSnapshot("connection", CoreTransport.Http));

        var response = MetricsDtoMapper.ToChannelMetrics(channel, catalog);

        response.Subscribers.Should().BeEmpty();
        response.SubscribersByProtocol.Should().ContainKey(SdkTransport.Http).WhoseValue.Should().Be(1);
    }

    [Fact]
    public void ChannelsSummary_ContainsLightweightPerChannelMetrics()
    {
        var channel = new FakeChannelMetricsSnapshot("cam")
        {
            Subscribers = [new SubscriberSnapshot { SubscriberId = "viewer", ConnectionId = "connection" }]
        };
        var catalog = new FakeCatalog(channel,
            new FakeConnectionMetricsSnapshot("connection", CoreTransport.Http));

        var response = MetricsDtoMapper.ToChannelsSummary(catalog);

        response.TotalChannels.Should().Be(1);
        response.TotalSubscribers.Should().Be(1);
        response.Channels.Should().ContainSingle().Which.ChannelPath.Should().Be("cam");
        response.Channels[0].SubscriberCount.Should().Be(1);
    }

    private sealed class FakeCatalog(
        IChannelMetricsSnapshot channel,
        IConnectionMetricsSnapshot connection) : IStreamMetricsCatalog
    {
        public IEnumerable<IChannelMetricsSnapshot> GetChannels() => [channel];

        public IChannelMetricsSnapshot? TryGetChannel(string path) =>
            channel.Channel.Equals(path, StringComparison.OrdinalIgnoreCase) ? channel : null;

        public IConnectionMetricsSnapshot? TryGetConnection(string connectionId) =>
            connection.ConnectionId == connectionId ? connection : null;
    }

    private sealed class FakeChannelMetricsSnapshot(string channel) : IChannelMetricsSnapshot
    {
        public string Channel { get; } = channel;
        public IReadOnlyList<StageTrackMetrics> Stages { get; init; } = [];
        public IReadOnlyList<TrackInfoSnapshot> TrackInfos { get; init; } = [];
        public long SourceReconnects { get; init; }
        public IReadOnlyList<SubscriberSnapshot> Subscribers { get; init; } = [];
    }

    private sealed class FakeConnectionMetricsSnapshot(string id, CoreTransport protocol) : IConnectionMetricsSnapshot
    {
        public string ConnectionId { get; } = id;
        public CoreTransport Protocol { get; } = protocol;
        public string RemoteEndPoint { get; } = "127.0.0.1:12345";
        public DateTime ConnectedAt { get; } = DateTime.UtcNow;
        public long BytesSent { get; } = 0;
        public long BytesReceived { get; } = 0;
    }
}
