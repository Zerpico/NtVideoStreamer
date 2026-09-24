using System;
using System.Runtime.CompilerServices;

namespace NtStreamer.Codec.Bitstream;

/// <summary>
/// MSB-first битовый ридер для elementary-stream заголовков (VP9 frame header, MPEG-4 VOL).
/// Бит-в-бит как libav mpeg4_bits (используется в webm-vpx.c ZLMediaKit). За границей данных
/// ставит HasError и возвращает 0, чтобы вызывающий мог прервать разбор, а не читать мусор.
/// </summary>
internal ref struct MsbBitReader
{
    private readonly ReadOnlySpan<byte> _data;
    private int _bitPos;
    private bool _error;

    public MsbBitReader(ReadOnlySpan<byte> data)
    {
        _data = data;
        _bitPos = 0;
        _error = false;
    }

    public readonly int BitsLeft => (_data.Length << 3) - _bitPos;

    /// <summary>Читает count (1..32) бит как unsigned int, MSB first.</summary>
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

    /// <summary>Пропускает count бит (любое положительное число).</summary>
    public void Skip(int count)
    {
        if (count <= 0)
            return;
        if (_bitPos + count > _data.Length * 8)
        {
            _error = true;
            _bitPos = _data.Length * 8;
            return;
        }
        _bitPos += count;
    }

    public readonly bool HasError => _error;
}
