using System;
using NtStreamer.Codec.Bitstream;
using Xunit;

namespace NtStreamer.Codec.Tests;

/// <summary>
/// Тесты определения keyframe VP8 по uncompressed data chunk (RFC 6386 §19.1).
/// Байты реального keyframe сняты с libvpx-битстрима (ffmpeg -c:v libvpx, IVF-дампы);
/// многопартиционный кейс повторяет структуру libvpx realtime: маленький control
/// partition, затем 3-байтные размеры остаточных партиций.
/// </summary>
public class Vp8FrameParserTests
{
    // "70 6E 00 9D 01 2A 40 01 F0 00" - keyframe 320x240 из реального дампа libvpx:
    // tag=0x006E70 (bit0=0 -> key, first_part_size=0x373), start code в [3..5].
    private static readonly byte[] RealKeyFrameHeader =
    {
        0x70, 0x6E, 0x00, 0x9D, 0x01, 0x2A, 0x40, 0x01, 0xF0, 0x00,
        0x00, 0x07, 0x08, 0x85, 0x85, 0x88, 0x85, 0x84, 0x88, 0x02,
    };

    [Fact]
    public void IsKeyFrame_RealSinglePartitionKeyFrame_ReturnsTrue()
    {
        Assert.True(Vp8FrameParser.IsKeyFrame(RealKeyFrameHeader));
        Assert.True(Vp8FrameParser.TryParseKeyFrameDimensions(RealKeyFrameHeader, out var w, out var h));
        Assert.Equal(320, w);
        Assert.Equal(240, h);
    }

    [Fact]
    public void IsKeyFrame_MultiPartitionKeyFrame_StartCodeUnaffected()
    {
        // libvpx realtime (threads=4): control partition = заголовок + горстка байт
        // (first_part_size ~ 6 НЕ считая uncompressed chunk), размеры остальных партиций
        // лежат ПОСЛЕ данных первой, поэтому start code остаётся в [3..5].
        const int controlSize = 6;
        byte[] tag = BuildTag(firstPartSize: controlSize, isKey: true);
        // partition1 (10 + 6 байт) | 3-байтный размер p2 | p2 (4) | 3-байтный размер p3 | p3 (5)
        var frame = new byte[10 + controlSize + 3 + 4 + 3 + 5];
        Array.Copy(tag, frame, 3);
        frame[3] = 0x9D; frame[4] = 0x01; frame[5] = 0x2A;
        frame[6] = 0x40; frame[7] = 0x01; // width  = 320 (LE, 14 бит)
        frame[8] = 0xF0; frame[9] = 0x00; // height = 240
        // [16..18] и [19..21] - little-endian 24-битные размеры партиций 2 и 3.
        frame[16] = 0x04; frame[19] = 0x05;

        Assert.True(Vp8FrameParser.IsKeyFrame(frame));
        Assert.True(Vp8FrameParser.TryParseKeyFrameDimensions(frame, out var w, out var h));
        Assert.Equal(320, w);
        Assert.Equal(240, h);
    }

    [Fact]
    public void IsKeyFrame_InterFrame_ReturnsFalse()
    {
        // Реальный inter из дампа: tag=0xF1 (bit0=1 -> inter), start code'а нет.
        byte[] inter = { 0xF1, 0x17, 0x00, 0x10, 0x11, 0x54, 0x00, 0x1E, 0xAA, 0x64 };
        Assert.False(Vp8FrameParser.IsKeyFrame(inter));
    }

    [Fact]
    public void IsKeyFrame_KeyBitClearButNoStartCode_ReturnsFalse()
    {
        // Bit0=0 (key), но байты [3..5] не 9D 01 2A - повреждённый/не VP8 кадр.
        var corrupted = (byte[])RealKeyFrameHeader.Clone();
        corrupted[4] = 0xFF;
        Assert.False(Vp8FrameParser.IsKeyFrame(corrupted));
    }

    [Fact]
    public void IsKeyFrame_TooShort_ReturnsFalse()
    {
        Assert.False(Vp8FrameParser.IsKeyFrame(RealKeyFrameHeader.AsSpan(0, 9)));
        Assert.False(Vp8FrameParser.IsKeyFrame(ReadOnlySpan<byte>.Empty));
    }

    /// <summary>frame_tag (RFC 6386 §19.1): LE 24-бит: bit0 - inter-флаг, bit4 - show_frame, bits 5..23 - first_part_size.</summary>
    private static byte[] BuildTag(int firstPartSize, bool isKey)
    {
        int tmp = (isKey ? 0 : 1) | (1 << 4) | ((firstPartSize & 0x7FFFF) << 5);
        return new byte[] { (byte)(tmp & 0xFF), (byte)((tmp >> 8) & 0xFF), (byte)((tmp >> 16) & 0xFF) };
    }
}
