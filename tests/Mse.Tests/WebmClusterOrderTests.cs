using FluentAssertions;
using NtStreamer.Codec.Media;
using NtStreamer.Codec.Muxer.Webm;
using NtStreamer.Core.Models;

namespace Mse.Tests;

/// <summary>
/// MSE/Chromium отвергает WebM-кластер, где SimpleBlock'и идут не по возрастанию времени.
/// Демуксер может отдавать пакеты в порядке хранения (Matroska допускает перестановки),
/// поэтому муксер обязан переупорядочивать блоки перед записью в кластер.
/// </summary>
public class WebmClusterOrderTests
{
    private static byte[] Vp9KeyFrame()
    {
        var b = new byte[64];
        b[0] = 0x82; b[1] = 0x49; b[2] = 0x83; b[3] = 0x42;
        return b;
    }

    private static byte[] OpusFrame() => new byte[40];

    [Fact]
    public void Blocks_AreEmittedInNonDecreasingTimestampOrder()
    {
        var segments = new List<byte[]>();
        var muxer = new WebmMuxer(1000, lease => segments.AddBytes(lease));
        var vp9 = new Vp9Track { Index = 0, TrackId = "v0" };
        vp9.SetDimensions(1920, 1080, 30);
        muxer.InitializeTrack(vp9);
        muxer.InitializeTrack(new OpusTrack { Index = 1, TrackId = "a1" });

        // Out-of-order input: audio20 arrives after video40.
        muxer.ProcessPacket(PooledMediaPacket.Create(Vp9KeyFrame(), CodecType.VP9, 0, TimeSpan.Zero, isKeyPacket: true));
        muxer.ProcessPacket(PooledMediaPacket.Create(Vp9KeyFrame(), CodecType.VP9, 0, TimeSpan.FromMilliseconds(40), isKeyPacket: true));
        muxer.ProcessPacket(PooledMediaPacket.Create(OpusFrame(), CodecType.OPUS, 1, TimeSpan.FromMilliseconds(20)));
        muxer.Flush();

        var media = segments.Skip(1).SelectMany(s => s).ToArray();
        var blocks = ParseSimpleBlocks(media);

        blocks.Should().HaveCount(3);
        var times = blocks.Select(b => b.RelMs).ToArray();
        times.Should().BeInAscendingOrder("Chromium rejects non-monotonic WebM clusters");
        times.Should().Equal(0, 20, 40);
    }

    /// <summary>Минимальный разбор: Cluster / Timestamp / SimpleBlock достаточно для проверки.</summary>
    private static List<(int Track, short RelMs)> ParseSimpleBlocks(byte[] data)
    {
        var blocks = new List<(int, short)>();
        var i = 0;
        while (i < data.Length)
        {
            if (i + 3 < data.Length && data[i] == 0x1F && data[i + 1] == 0x43 && data[i + 2] == 0xB6 && data[i + 3] == 0x75)
            {
                i += 4;
                var (len, _) = ReadVint(data, i);
                i += len;
                continue;
            }

            if (data[i] == 0xE7) // Timestamp
            {
                i += 1;
                var (len, size) = ReadVint(data, i);
                i += len + (int)size;
                continue;
            }

            if (data[i] == 0xA3) // SimpleBlock
            {
                i += 1;
                var (len, size) = ReadVint(data, i);
                i += len;
                var end = i + (int)size;

                var (trackLen, track) = ReadVint(data, i);
                i += trackLen;
                var rel = (short)((data[i] << 8) | data[i + 1]);
                blocks.Add(((int)track, rel));
                i = end;
                continue;
            }

            i++;
        }

        return blocks;
    }

    private static (int Length, ulong Value) ReadVint(byte[] data, int offset)
    {
        var first = data[offset];
        var length = 1;
        var mask = 0x80;
        while (length <= 8 && (first & mask) == 0)
        {
            mask >>= 1;
            length++;
        }

        ulong value = (ulong)(first & (mask - 1));
        for (var k = 1; k < length; k++)
            value = (value << 8) | data[offset + k];
        return (length, value);
    }
}
