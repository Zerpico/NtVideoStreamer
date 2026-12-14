using FluentAssertions;
using NtStreamer.Codec.Media;
using NtStreamer.Core.Models;
using NtStreamer.Rtmp.Session;
using Rtmp.Tests.TestDoubles;

namespace Rtmp.Tests;

public class RtmpSubscriberTests
{
    [Fact]
    public async Task SendsSequenceHeadersAndFrames()
    {
        var (video, audio) = ReadyTracks();
        var channel = new LoopbackChannel("cam", video, audio);
        var sent = new List<(byte Type, byte[] Payload)>();
        var subscriber = new RtmpSubscriber(channel, "rtmp:test", [0, 1],
            (type, _, _, payload) =>
            {
                lock (sent)
                    sent.Add((type, payload.ToArray()));
                return true;
            },
            "conn");
        using var reader = new TestPacketReader();
        reader.Add(PooledMediaPacket.Create([0, 0, 1, 0x65, 1], CodecType.H264, 0, TimeSpan.Zero, true));
        reader.Add(PooledMediaPacket.Create([0xFF, 0xF1, 0, 0, 0, 0, 0, 1, 2], CodecType.AAC, 1, TimeSpan.Zero));

        subscriber.StartReading(reader);
        await WaitUntil(() =>
        {
            lock (sent)
                return sent.Count >= 4;
        });

        subscriber.SentPackets.Should().Be(2);
        lock (sent)
        {
            sent.Count(m => m.Type == 9).Should().Be(2);
            sent.Count(m => m.Type == 8).Should().Be(2);
            sent.Where(m => m.Type == 9).Select(m => m.Payload[1]).Should().Equal(0x00, 0x01);
        }

        subscriber.Dispose();
    }

    [Fact]
    public async Task SendFailureStopsSubscriber()
    {
        var (video, audio) = ReadyTracks();
        var channel = new LoopbackChannel("cam", video, audio);
        var subscriber = new RtmpSubscriber(channel, "rtmp:test", [0, 1],
            (_, _, _, _) => false, "conn");
        using var reader = new TestPacketReader();
        reader.Add(PooledMediaPacket.Create([0, 0, 1, 0x65, 1], CodecType.H264, 0, TimeSpan.Zero, true));

        subscriber.StartReading(reader);
        await subscriber.Completion.WaitAsync(TimeSpan.FromSeconds(5));

        subscriber.SentPackets.Should().Be(0);
    }

    private static (H264Track Video, AACTrack Audio) ReadyTracks()
    {
        var video = new H264Track { Index = 0, TrackId = "v0" };
        video.SetParameterSets([0x67, 0x64, 0x00, 0x1F], [0x68, 0xEE]);
        var audio = new AACTrack { Index = 1, TrackId = "a1" };
        audio.Configure(44100, 2, [0x12, 0x10]);
        return (video, audio);
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (DateTime.UtcNow < deadline)
        {
            if (condition())
                return;
            await Task.Delay(10);
        }

        throw new TimeoutException();
    }
}
