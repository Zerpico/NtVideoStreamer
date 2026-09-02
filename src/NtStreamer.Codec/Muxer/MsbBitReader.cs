using System.Runtime.CompilerServices;

namespace NtStreamer.Codec.Muxer;

/// <summary>
/// Minimal most-significant-bit-first bit reader for elementary-stream headers
/// (VP9 frame header, MPEG-4 VOL). Bit-exact counterpart of libav's <c>mpeg4_bits</c>
/// used by ZLMediaKit's <c>webm-vpx.c</c>. Returns -1 past the end so callers can bail
/// instead of reading garbage.
/// </summary>
internal sealed class MsbBitReader(byte[] data)
{
    private readonly byte[] _data = data;
    private int _bitPos;
    private bool _error;

    public int BitsLeft => (_data.Length << 3) - _bitPos;

    /// <summary>Read <paramref name="count"/> (1..32) bits as an unsigned int, MSB first.</summary>
    public int Read(int count)
    {
        if (count is < 1 or > 32 || _bitPos + count > _data.Length * 8)
        {
            _error = true;
            return 0;
        }

        int value = 0;
        for (int i = 0; i < count; i++)
        {
            int byteIndex = _bitPos >> 3;
            int bit = (_data[byteIndex] >> (7 - (_bitPos & 7))) & 1;
            value = (value << 1) | bit;
            _bitPos++;
        }

        return value;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int ReadBit() => Read(1);

    public bool HasError => _error;
}
