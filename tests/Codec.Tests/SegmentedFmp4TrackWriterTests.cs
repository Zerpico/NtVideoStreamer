using System.Buffers;
using FluentAssertions;
using Mp4BoxKit;
using NtStreamer.Codec.Media;
using NtStreamer.Codec.Muxer.Segmented;
using NtStreamer.Core.Models;

namespace Codec.Tests;

public sealed class SegmentedFmp4TrackWriterTests
{
    [Fact]
    public void DisposingWriterAndSegmentsReturnsAllPooledBuffers()
    {
        var packets = LoadPackets("vp9.pkts");
        var track = new Vp9Track { Index = 0, TrackId = "v0" };
        track.TryUpdateFromAccessUnit(packets[0], isKeyFrame: true);
        track.SetDimensions(track.Width, track.Height, 25);
        var pool = new TrackingMemoryPool();
        var segments = new List<Fmp4Segment>();
        try
        {
            using (var writer = new SegmentedFmp4TrackWriter(
                track, TimeSpan.FromMilliseconds(500), TimeSpan.Zero, segments.Add, pool))
            {
                for (var i = 0; i < 50; i++)
                {
                    using var packet = PooledMediaPacket.Create(
                        packets[i % packets.Length], CodecType.VP9, streamIndex: 0,
                        TimeSpan.FromSeconds(i / 25.0), isKeyPacket: i % 25 == 0);
                    writer.WritePacket(packet);
                }
                writer.Complete();
            }

            pool.Rented.Should().BeGreaterThan(0);
            foreach (var segment in segments)
                segment.Dispose();
            pool.Returned.Should().Be(pool.Rented);
        }
        finally
        {
            foreach (var segment in segments)
                segment.Dispose();
        }
    }

    [Fact]
    public void WritesInitAndKeyframeAlignedMediaSegmentsWithMetadata()
    {
        var packets = LoadPackets("vp9.pkts");
        var track = new Vp9Track { Index = 0, TrackId = "v0" };
        track.TryUpdateFromAccessUnit(packets[0], isKeyFrame: true);
        track.SetDimensions(track.Width, track.Height, 25);

        var segments = new List<Fmp4Segment>();
        try
        {
            using var writer = new SegmentedFmp4TrackWriter(
                track,
                TimeSpan.FromMilliseconds(300),
                TimeSpan.Zero,
                segments.Add);

            for (var i = 0; i < packets.Length; i++)
            {
                using var packet = PooledMediaPacket.Create(
                    packets[i], CodecType.VP9, streamIndex: 0,
                    TimeSpan.FromSeconds(i / 25.0), isKeyPacket: i % 10 == 0);
                writer.WritePacket(packet);
            }

            writer.Complete();

            segments.Should().NotBeEmpty();
            segments[0].Kind.Should().Be(Fmp4SegmentKind.Initialization);
            var media = segments.Where(segment => segment.Kind == Fmp4SegmentKind.Media).ToList();
            media.Should().HaveCountGreaterThanOrEqualTo(2);
            media.Select(segment => segment.SequenceNumber).Should().Equal(
                Enumerable.Range(1, media.Count).Select(i => (uint)i));
            media.Should().OnlyContain(segment =>
                segment.StartsWithKeyFrame &&
                segment.Duration > 0 &&
                segment.TimeScale == 90_000 &&
                segment.Data.Length > 0);
            media.Zip(media.Skip(1), (left, right) => right.EarliestPresentationTime > left.EarliestPresentationTime)
                .Should().OnlyContain(value => value);
        }
        finally
        {
            foreach (var segment in segments)
                segment.Dispose();
        }
    }

    [Fact]
    public void ManualBoundaryWriterEmitsMediaOnlyOnFlush()
    {
        var audio = new OpusTrack { Index = 0, TrackId = "a0", TimebaseDen = 48_000 };
        var segments = new List<Fmp4Segment>();
        try
        {
            using var writer = new SegmentedFmp4TrackWriter(
                audio,
                TimeSpan.FromSeconds(1),
                TimeSpan.Zero,
                segments.Add,
                manualFragmentBoundary: true);

            for (var i = 0; i < 100; i++)
            {
                using var packet = PooledMediaPacket.Create(
                    new byte[40], CodecType.OPUS, streamIndex: 0,
                    TimeSpan.FromMilliseconds(i * 20));
                packet.Duration = TimeSpan.FromMilliseconds(20);
                writer.WritePacket(packet);
            }

            segments.Where(segment => segment.Kind == Fmp4SegmentKind.Media)
                .Should().BeEmpty();

            writer.Flush();
            var media = segments.Where(segment => segment.Kind == Fmp4SegmentKind.Media).ToList();
            media.Should().ContainSingle();
            media[0].SampleCount.Should().Be(100);
        }
        finally
        {
            foreach (var segment in segments)
                segment.Dispose();
        }
    }

    private sealed class TrackingMemoryPool : MemoryPool<byte>
    {
        private int _rented;
        private int _returned;
        public int Rented => Volatile.Read(ref _rented);
        public int Returned => Volatile.Read(ref _returned);
        public override int MaxBufferSize => int.MaxValue;

        public override IMemoryOwner<byte> Rent(int minBufferSize = -1)
        {
            if (minBufferSize == 0 || minBufferSize < -1)
                throw new ArgumentOutOfRangeException(nameof(minBufferSize));
            Interlocked.Increment(ref _rented);
            return new Owner(this, new byte[Math.Max(1, minBufferSize)]);
        }

        protected override void Dispose(bool disposing)
        {
        }

        private sealed class Owner(TrackingMemoryPool pool, byte[] buffer) : IMemoryOwner<byte>
        {
            private int _disposed;
            public Memory<byte> Memory => buffer;
            public void Dispose()
            {
                if (Interlocked.Exchange(ref _disposed, 1) == 0)
                    Interlocked.Increment(ref pool._returned);
            }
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
