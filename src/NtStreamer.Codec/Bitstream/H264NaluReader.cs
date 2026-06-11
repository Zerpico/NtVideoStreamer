using System;
using System.Collections.Generic;

namespace NtStreamer.Codec.Bitstream;

/// <summary>
/// Утилита для извлечения NALU из access-unit'а в одном из двух форматов:
///   * Annex-B   — NALU разделены start-code'ами 00 00 00 01 / 00 00 01;
///   * AVCC     — каждому NALU предшествует 4-байтная BE-длина.
///
/// Возвращает срезы <see cref="ReadOnlyMemory{Byte}"/> поверх исходного буфера —
/// никаких аллокаций массивов, никаких копий байт. Время жизни срезов равно
/// времени жизни источника (например <see cref="System.Buffers.IMemoryOwner{T}.Memory"/>).
///
/// Используется RTP-пакетизатором, чтобы не плодить промежуточные буферы.
/// </summary>
public static class H264NaluReader
{
    /// <summary>
    /// Распарсить access-unit и вернуть список NALU. Автоопределяет формат.
    /// </summary>
    public static List<ReadOnlyMemory<byte>> ExtractNalus(ReadOnlyMemory<byte> accessUnit)
    {
        var list = new List<ReadOnlyMemory<byte>>(4);
        if (accessUnit.IsEmpty) return list;

        var span = accessUnit.Span;
        if (LooksLikeAnnexB(span))
            ParseAnnexB(accessUnit, list);
        else
            ParseAvcc(accessUnit, list);

        return list;
    }

    public static bool LooksLikeAnnexB(ReadOnlySpan<byte> data)
    {
        if (data.Length < 3) return false;
        if (data[0] == 0 && data[1] == 0 && data[2] == 1) return true;
        if (data.Length >= 4 && data[0] == 0 && data[1] == 0 && data[2] == 0 && data[3] == 1) return true;
        return false;
    }

    private static void ParseAnnexB(ReadOnlyMemory<byte> au, List<ReadOnlyMemory<byte>> result)
    {
        var span = au.Span;
        int i = 0;
        while (i < span.Length)
        {
            int sc = FindStartCode(span, i, out int scLen);
            if (sc < 0) return;
            int naluStart = sc + scLen;
            int next = FindStartCode(span, naluStart, out _);
            int naluEnd = next < 0 ? span.Length : next;
            if (naluEnd > naluStart)
                result.Add(au.Slice(naluStart, naluEnd - naluStart));
            if (next < 0) return;
            i = next;
        }
    }

    private static int FindStartCode(ReadOnlySpan<byte> data, int from, out int scLen)
    {
        for (int i = from; i + 2 < data.Length; i++)
        {
            if (data[i] == 0 && data[i + 1] == 0)
            {
                if (data[i + 2] == 1) { scLen = 3; return i; }
                if (i + 3 < data.Length && data[i + 2] == 0 && data[i + 3] == 1) { scLen = 4; return i; }
            }
        }
        scLen = 0;
        return -1;
    }

    private static void ParseAvcc(ReadOnlyMemory<byte> au, List<ReadOnlyMemory<byte>> result)
    {
        var span = au.Span;
        int i = 0;
        while (i + 4 <= span.Length)
        {
            int len = (span[i] << 24) | (span[i + 1] << 16) | (span[i + 2] << 8) | span[i + 3];
            i += 4;
            if (len <= 0 || i + len > span.Length) return;
            result.Add(au.Slice(i, len));
            i += len;
        }
    }
}
