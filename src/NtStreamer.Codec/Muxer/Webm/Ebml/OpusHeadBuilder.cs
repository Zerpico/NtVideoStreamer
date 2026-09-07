using System;
using System.Text;

namespace NtStreamer.Codec.Muxer.Webm.Ebml;

/// <summary>
/// Синтез OpusHead (RFC 7845 §5.1) — обязательный CodecPrivate для A_OPUS в WebM.
/// Порт opus-head.c из ZLMediaKit. Многобайтовые поля — little-endian.
/// </summary>
internal static class OpusHeadBuilder
{
    /// <summary>Стандартный pre-skip для Opus (те же 3840, что использует fMP4-путь).</summary>
    public const ushort DefaultPreSkip = 3840;

    /// <summary>SeekPreRoll для WebM/MSE: 80 мс в наносекундах.</summary>
    public const ulong SeekPreRollNs = 80_000_000;

    /// <summary>
    /// Строит OpusHead: "OpusHead"(8) + version(1) + channels(1) + preSkip(LE16) +
    /// inputSampleRate(LE32) + outputGain(LE16) + channelMappingFamily(1).
    /// </summary>
    public static byte[] Build(int channels, int inputSampleRate, ushort preSkip = DefaultPreSkip)
    {
        var buf = new byte[19];
        Encoding.ASCII.GetBytes("OpusHead").CopyTo(buf, 0); // 0..7
        buf[8] = 1;                                          // version
        buf[9] = (byte)Math.Clamp(channels, 1, 255);        // channel count
        WriteLe16(buf, 10, preSkip);                         // pre-skip
        WriteLe32(buf, 12, (uint)Math.Max(0, inputSampleRate)); // input sample rate
        WriteLe16(buf, 16, 0);                               // output gain = 0
        buf[18] = 0;                                         // channel mapping family = 0
        return buf;
    }

    /// <summary>CodecDelay (ns) из pre-skip: preSkip тиков при 48кГц.</summary>
    public static ulong CodecDelayNs(ushort preSkip = DefaultPreSkip) =>
        (ulong)preSkip * 1_000_000_000UL / 48_000UL;

    private static void WriteLe16(byte[] buf, int offset, ushort value)
    {
        buf[offset] = (byte)(value & 0xFF);
        buf[offset + 1] = (byte)((value >> 8) & 0xFF);
    }

    private static void WriteLe32(byte[] buf, int offset, uint value)
    {
        buf[offset] = (byte)(value & 0xFF);
        buf[offset + 1] = (byte)((value >> 8) & 0xFF);
        buf[offset + 2] = (byte)((value >> 16) & 0xFF);
        buf[offset + 3] = (byte)((value >> 24) & 0xFF);
    }
}
