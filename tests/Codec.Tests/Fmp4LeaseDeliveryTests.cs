using FluentAssertions;
using NtStreamer.Codec.Media;
using NtStreamer.Codec.Muxer.Fmp4;
using NtStreamer.Core.Buffers;
using NtStreamer.Core.Models;

namespace Codec.Tests;

public sealed class Fmp4LeaseDeliveryTests
{
    private static readonly byte[] Sps = { 0x67, 0x42, 0x00, 0x0A, 0xF8, 0x41, 0xA2 };
    private static readonly byte[] Pps = { 0x68, 0xCE, 0x38, 0x80 };

    private static byte[] AnnexB(byte[] nal) =>
        new byte[] { 0x00, 0x00, 0x00, 0x01 }.Concat(nal).ToArray();

    private static byte[] AnnexB(byte nalHeader, byte marker) =>
        new byte[] { 0x00, 0x00, 0x00, 0x01, nalHeader, marker };

    [Fact]
    public void ConsumerLease_StaysValidAfterCallbackAndMuxerDisposeUntilReleased()
    {
        var leases = new List<MediaBufferLease>();
        using (var muxer = new Fmp4Muxer(300, lease => leases.Add(lease)))
        {
            var track = new H264Track { Index = 0, TrackId = "v0", TimebaseDen = 90000 };
            track.TryUpdateFromAccessUnit(
                AnnexB(Sps).Concat(AnnexB(Pps)).ToArray(), isKeyFrame: true);
            muxer.InitializeTrack(track);

            for (var i = 0; i < 12; i++)
            {
                var packet = PooledMediaPacket.Create(
                    AnnexB(i % 12 == 0 ? (byte)0x65 : (byte)0x41, (byte)(i + 1)),
                    CodecType.H264,
                    streamIndex: 0,
                    TimeSpan.FromMilliseconds(i * 40),
                    isKeyPacket: i % 12 == 0);
                muxer.ProcessPacket(packet);
            }
            muxer.Flush();
        }

        leases.Should().NotBeEmpty();
        var first = leases[0];
        first.Data.Length.Should().BeGreaterThan(0);
        first.TryAddRef().Should().BeTrue();
        first.Release();
        first.Data.Length.Should().BeGreaterThan(0);

        foreach (var lease in leases)
            lease.Release();

        var act = () => _ = first.Data;
        act.Should().Throw<ObjectDisposedException>();
    }
}
