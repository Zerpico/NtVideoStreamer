using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NtStreamer.Codec.Media;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Configuration;
using NtStreamer.Core.Models;
using NtStreamer.Core.Models.Delivery;
using NtStreamer.Delivery.Hls;

namespace Hls.Tests;

public sealed class HlsStreamPackagerTests
{
    [Fact]
    public void DeliveryProvider_ExposesHlsMasterPathAndFmp4Tracks()
    {
        var provider = new HlsDeliveryProvider();
        var channel = new FakeHlsChannel("cam/one",
            new Vp9Track { Index = 0, TrackId = "v0" },
            new OpusTrack { Index = 1, TrackId = "a1" });

        provider.Id.Should().Be("hls");
        provider.Transport.Should().Be(StreamTransport.Http);
        provider.Container.Should().Be(StreamContainer.Fmp4);
        provider.BuildPath("cam/one").Should().Be("/hls/cam%2Fone/master.m3u8");
        provider.SelectTracks(channel).Select(track => track.Index).Should().Equal(0, 1);
    }

    [Fact]
    public async Task ReadySnapshotServesPlaylistAndKeepsInflightSegmentAliveAfterEviction()
    {
        var packets = LoadPackets("vp9.pkts");
        var track = new Vp9Track { Index = 0, TrackId = "v0" };
        track.TryUpdateFromAccessUnit(packets[0], isKeyFrame: true);
        track.SetDimensions(track.Width, track.Height, 25);
        var channel = new FakeHlsChannel("cam", track);
        var config = new MuxerConfig
        {
            SegmentDurationMs = 1000,
            WindowSegments = 3,
            IdleTimeoutSeconds = 60,
            MaxTotalSegmentBytes = 64L * 1024 * 1024,
            MaxActiveStreams = 4
        };
        using var registry = new HlsStreamRegistry(
            Options.Create(config), NullLoggerFactory.Instance);
        var packager = registry.Acquire(channel);
        packager.Should().NotBeNull();
        packager!.StartupMode.Should().Be(MediaSubscriberStartupMode.Snapshot);

        PublishFrames(channel, packets, start: 0, count: 60);
        var snapshot = await packager!.WaitForReadyAsync(TimeSpan.FromSeconds(10), CancellationToken.None);
        snapshot.Should().NotBeNull();
        System.Text.Encoding.UTF8.GetString(snapshot!.MasterPlaylistUtf8)
            .Should().Contain("main/media.m3u8");
        var variant = snapshot.Variants.Single();
        variant.Id.Should().Be("main");
        variant.HasVideo.Should().BeTrue();
        variant.ContentType.Should().Be("video/mp4");
        System.Text.Encoding.UTF8.GetString(variant.MediaPlaylistUtf8)
            .Should().Contain("#EXT-X-MAP:URI=\"init/" + snapshot.PresentationId + "\"");
        variant.TryAcquireSegment(1, out var inflight).Should().BeTrue();
        inflight.Should().NotBeNull();
        inflight!.Data.Length.Should().BeGreaterThan(0);
        registry.ReservedBytes.Should().BeGreaterThan(0);

        PublishFrames(channel, packets, start: 60, count: 41);
        await WaitUntilAsync(() =>
        {
            var current = packager.CurrentSnapshot;
            return current is not null &&
                current.Variants
                    .SelectMany(item => item.Segments)
                    .All(segment => segment.Number != 1);
        }, TimeSpan.FromSeconds(10));

        inflight.Data.Length.Should().BeGreaterThan(0);
        inflight.Release();
        Assert.Throws<ObjectDisposedException>(() => _ = inflight.Data);

        registry.Dispose();
        await packager.Completion.WaitAsync(TimeSpan.FromSeconds(5));
        registry.ReservedBytes.Should().Be(0);
    }

    [Fact]
    public async Task LogicalHttpClientsAreGroupMembersAndExpireByTtl()
    {
        var events = new List<object>();
        var video = new Vp9Track { Index = 0, TrackId = "v0" };
        video.SetDimensions(320, 240, 25);
        var channel = new FakeHlsChannel("cam", video);
        var config = new MuxerConfig
        {
            SegmentDurationMs = 1000,
            WindowSegments = 3,
            IdleTimeoutSeconds = 60,
            MaxActiveStreams = 4
        };
        using var registry = new HlsStreamRegistry(
            Options.Create(config), NullLoggerFactory.Instance, new RecordingSink(events));
        var packager = registry.Acquire(channel);
        packager.Should().NotBeNull();

        var first = packager!.TouchClient("10.0.0.5", "VLC/3", "10.0.0.5:5000");
        var second = packager.TouchClient("10.0.0.5", "VLC/3", "10.0.0.5:5001");
        second.Should().BeSameAs(first);
        packager.GetMembers().Should().ContainSingle();
        first!.ReportSent(1234);

        packager.CleanupClients(DateTimeOffset.UtcNow.AddSeconds(61));
        packager.GetMembers().Should().BeEmpty();

        registry.Dispose();
        await packager.Completion.WaitAsync(TimeSpan.FromSeconds(5));
    }

    private sealed class RecordingSink(List<object> events) : NtStreamer.Core.Abstractions.Telemetry.IMetricsSink
    {
        public void Record<T>(T evt) where T : struct, NtStreamer.Core.Abstractions.Telemetry.IMetricEvent
            => events.Add(evt);
    }

    private static void PublishFrames(
        FakeHlsChannel channel, byte[][] packets, int start, int count)
    {
        for (var i = start; i < start + count; i++)
        {
            var packet = PooledMediaPacket.Create(
                packets[i % packets.Length],
                CodecType.VP9,
                streamIndex: 0,
                TimeSpan.FromSeconds(i / 25.0),
                isKeyPacket: i % 25 == 0);
            channel.Publish(packet);
        }
    }

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = DateTimeOffset.UtcNow + timeout;
        while (!condition())
        {
            if (DateTimeOffset.UtcNow >= deadline)
                throw new TimeoutException("Condition was not met in time.");
            await Task.Delay(20);
        }
    }

    private static byte[][] LoadPackets(string fixture)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Data", fixture);
        using var fs = File.OpenRead(path);
        using var br = new BinaryReader(fs);
        var list = new List<byte[]>();
        while (fs.Position < fs.Length)
            list.Add(br.ReadBytes(br.ReadInt32()));
        return list.ToArray();
    }
}
