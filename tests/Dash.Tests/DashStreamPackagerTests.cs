using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NtStreamer.Codec.Media;
using NtStreamer.Core.Abstractions.Telemetry;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Configuration;
using NtStreamer.Core.Models;
using NtStreamer.Core.Models.Delivery;
using NtStreamer.Core.Models.Telemetry;
using NtStreamer.Delivery.Dash;

namespace Dash.Tests;

public sealed class DashStreamPackagerTests
{
    [Fact]
    public async Task ReadySnapshotServesSegmentsAndKeepsInflightSegmentAliveAfterEviction()
    {
        var packets = LoadPackets("vp9.pkts");
        var track = new Vp9Track { Index = 0, TrackId = "v0" };
        track.TryUpdateFromAccessUnit(packets[0], isKeyFrame: true);
        track.SetDimensions(track.Width, track.Height, 25);
        var channel = new FakeDashChannel("cam", track);
        var config = new MuxerConfig
        {
            SegmentDurationMs = 1000,
            WindowSegments = 3,
            IdleTimeoutSeconds = 60,
            MaxTotalSegmentBytes = 64L * 1024 * 1024,
            MaxActiveStreams = 4
        };
        using var registry = new DashStreamRegistry(
            Options.Create(config), NullLoggerFactory.Instance);
        var packager = registry.Acquire(channel);
        packager.Should().NotBeNull();
        packager!.StartupMode.Should().Be(MediaSubscriberStartupMode.Snapshot);

        PublishFrames(channel, packets, start: 0, count: 60);
        var snapshot = await packager!.WaitForReadyAsync(TimeSpan.FromSeconds(10), CancellationToken.None);
        snapshot.Should().NotBeNull();
        snapshot!.TryAcquireSegment(snapshot.PresentationId, "video", 1, out var inflight)
            .Should().BeTrue();
        inflight.Should().NotBeNull();
        inflight!.Data.Length.Should().BeGreaterThan(0);
        registry.ReservedBytes.Should().BeGreaterThan(0);

        PublishFrames(channel, packets, start: 60, count: 41);
        await WaitUntilAsync(() =>
        {
            var current = packager.CurrentSnapshot;
            return current is not null &&
                current.Representations
                    .SelectMany(rep => rep.Segments)
                    .All(segment => segment.Number != 1);
        }, TimeSpan.FromSeconds(10));

        // HTTP-читатель всё ещё держит старую ссылку: буфер обязан быть жив.
        inflight.Data.Length.Should().BeGreaterThan(0);
        inflight.Release();
        Assert.Throws<ObjectDisposedException>(() => _ = inflight.Data);

        var current = packager.CurrentSnapshot;
        registry.Dispose();
        await packager.Completion.WaitAsync(TimeSpan.FromSeconds(5));
        registry.ReservedBytes.Should().Be(0);
        if (current is not null)
        {
            foreach (var rep in current.Representations)
            {
                if (rep.Init.TryAddRef())
                {
                    rep.Init.Release();
                    throw new InvalidOperationException("Init segment is still alive after packager dispose.");
                }
                foreach (var segment in rep.Segments)
                {
                    if (segment.TryAddRef())
                    {
                        segment.Release();
                        throw new InvalidOperationException("Media segment is still alive after packager dispose.");
                    }
                }
            }
        }
    }

    [Fact]
    public async Task AudioSegmentsFlushWithVideoSegmentsAndKeepNumbersAligned()
    {
        var packets = LoadPackets("vp9.pkts");
        var video = new Vp9Track { Index = 0, TrackId = "v0" };
        video.TryUpdateFromAccessUnit(packets[0], isKeyFrame: true);
        video.SetDimensions(video.Width, video.Height, 25);
        var audio = new OpusTrack { Index = 1, TrackId = "a1", TimebaseDen = 48_000 };
        var channel = new FakeDashChannel("av", video, audio);
        var config = new MuxerConfig
        {
            SegmentDurationMs = 1000,
            WindowSegments = 6,
            IdleTimeoutSeconds = 60,
            MaxTotalSegmentBytes = 64L * 1024 * 1024,
            MaxActiveStreams = 4
        };
        using var registry = new DashStreamRegistry(
            Options.Create(config), NullLoggerFactory.Instance);
        var packager = registry.Acquire(channel);
        packager.Should().NotBeNull();

        for (var frame = 0; frame < 125; frame++)
        {
            channel.Publish(PooledMediaPacket.Create(
                packets[frame % packets.Length], CodecType.VP9, streamIndex: 0,
                TimeSpan.FromMilliseconds(frame * 40), isKeyPacket: frame % 25 == 0));
            for (var j = 0; j < 2; j++)
            {
                var audioPacket = PooledMediaPacket.Create(
                    new byte[40], CodecType.OPUS, streamIndex: 1,
                    TimeSpan.FromMilliseconds(frame * 40 + j * 20));
                audioPacket.Duration = TimeSpan.FromMilliseconds(20);
                channel.Publish(audioPacket);
            }
        }

        var snapshot = await packager!.WaitForReadyAsync(TimeSpan.FromSeconds(10), CancellationToken.None);
        snapshot.Should().NotBeNull();
        var videoRep = snapshot!.Representations.Single(rep => rep.Id == "video");
        var audioRep = snapshot.Representations.Single(rep => rep.Id == "audio");
        videoRep.Segments.Select(segment => segment.Number)
            .Should().Equal(audioRep.Segments.Select(segment => segment.Number));
        videoRep.Segments.Count.Should().Be(audioRep.Segments.Count);
        videoRep.Segments.Count.Should().BeGreaterThan(1);
        foreach (var (videoSegment, audioSegment) in videoRep.Segments.Zip(audioRep.Segments))
        {
            var videoStart = videoSegment.EarliestPresentationTime / (double)videoSegment.TimeScale;
            var audioStart = audioSegment.EarliestPresentationTime / (double)audioSegment.TimeScale;
            Math.Abs(videoStart - audioStart).Should().BeLessThan(0.15);
        }

        registry.Dispose();
        await packager.Completion.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task LogicalHttpClientsAreGroupMembersAndExpireByTtl()
    {
        var events = new List<object>();
        var video = new Vp9Track { Index = 0, TrackId = "v0" };
        video.SetDimensions(320, 240, 25);
        var channel = new FakeDashChannel("cam", video);
        var config = new MuxerConfig
        {
            SegmentDurationMs = 1000,
            WindowSegments = 3,
            IdleTimeoutSeconds = 60,
            MaxActiveStreams = 4
        };
        using var registry = new DashStreamRegistry(
            Options.Create(config), NullLoggerFactory.Instance, new RecordingSink(events));
        var packager = registry.Acquire(channel);
        packager.Should().NotBeNull();

        var first = packager!.TouchClient("10.0.0.5", "VLC/3", "10.0.0.5:5000");
        var second = packager.TouchClient("10.0.0.5", "VLC/3", "10.0.0.5:5001");
        first.Should().NotBeNull();
        second.Should().BeSameAs(first);
        packager.GetMembers().Should().ContainSingle().Which.Should().BeSameAs(first);
        first!.ReportSent(1234);

        var other = packager.TouchClient("10.0.0.6", "mpv", "10.0.0.6:5002");
        other.Should().NotBeNull();
        packager.GetMembers().Should().HaveCount(2);
        events.OfType<ConnectionOpenedMetric>().Should().HaveCount(2)
            .And.OnlyContain(evt => evt.Protocol == StreamTransport.Http);
        events.OfType<ConnectionSendMetric>().Should().ContainSingle(evt => evt.Bytes == 1234);

        packager.CleanupClients(DateTimeOffset.UtcNow.AddSeconds(61));
        packager.GetMembers().Should().BeEmpty();
        events.OfType<ConnectionClosedMetric>().Should().HaveCount(2);

        registry.Dispose();
        await packager.Completion.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task RegistryEnforcesActiveStreamLimitAndCleansIdleStreams()
    {
        var video = new Vp9Track { Index = 0, TrackId = "v0" };
        video.SetDimensions(320, 240, 25);
        var config = new MuxerConfig
        {
            MaxActiveStreams = 1,
            IdleTimeoutSeconds = 15,
            SegmentDurationMs = 1000,
            WindowSegments = 3
        };
        using var registry = new DashStreamRegistry(
            Options.Create(config), NullLoggerFactory.Instance);

        var firstChannel = new FakeDashChannel("first", video);
        var secondChannel = new FakeDashChannel("second", video);
        var first = registry.Acquire(firstChannel);
        first.Should().NotBeNull();
        registry.Acquire(secondChannel).Should().BeNull();

        registry.CleanupIdle(DateTimeOffset.UtcNow.AddHours(1));
        await first!.Completion.WaitAsync(TimeSpan.FromSeconds(5));
        registry.ActiveStreams.Should().Be(0);

        var second = registry.Acquire(secondChannel);
        second.Should().NotBeNull();
        registry.ActiveStreams.Should().Be(1);
        registry.Dispose();
    }

    private sealed class RecordingSink(List<object> events) : IMetricsSink
    {
        public void Record<T>(T evt) where T : struct, IMetricEvent => events.Add(evt);
    }

    private static void PublishFrames(
        FakeDashChannel channel, byte[][] packets, int start, int count)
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
