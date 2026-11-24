using NtStreamer.Application.Services;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Abstractions.Telemetry;
using NtStreamer.Core.Configuration;
using NtStreamer.Core.Models;
using NtStreamer.Core.Models.Telemetry;

namespace NtStreamer.Core.Tests;

public class MediaChannelPublishTests
{
    [Fact]
    public void PacketOfUndeclaredTrackIsDroppedWithoutStoppingPublication()
    {
        var sink = new CapturingSink();
        using var channel = new MediaChannel("/live/test", new CommonConfig(), sink);
        channel.InitializeTracks(new MediaTrack[] { new FakeVideoTrack { Index = 0, TrackId = "v0" } });

        using (var foreign = PooledMediaPacket.Create(new byte[] { 9 }, CodecType.H264, 5, TimeSpan.Zero))
            channel.Publish(foreign);

        using (var declared = PooledMediaPacket.Create(new byte[] { 1, 2 }, CodecType.H264, 0, TimeSpan.Zero, true))
            channel.Publish(declared);

        Assert.Equal([0], sink.TrackIndices);
        Assert.True(sink.PacketCount(0) == 1, "Объявленный трек должен публиковаться и после чужого пакета.");
    }

    private sealed class CapturingSink : IMetricsSink
    {
        private readonly object _lock = new();
        private readonly List<ChannelPacketMetric> _packets = new();

        public IReadOnlyList<int> TrackIndices
        {
            get { lock (_lock) return _packets.Select(packet => packet.TrackIndex).ToArray(); }
        }

        public int PacketCount(int trackIndex)
        {
            lock (_lock) return _packets.Count(packet => packet.TrackIndex == trackIndex);
        }

        public void Record<T>(T evt) where T : struct, IMetricEvent
        {
            if (evt is not ChannelPacketMetric packet)
                return;

            lock (_lock) _packets.Add(packet);
        }
    }

    private sealed class FakeVideoTrack : VideoTrack
    {
        public override CodecType CodecType => CodecType.H264;
        public override string SdpCodecName => "H264";
        public override bool IsConfigReady => true;
        public override string BuildSdpMediaSection(int rtpPayloadType) => string.Empty;
    }
}
