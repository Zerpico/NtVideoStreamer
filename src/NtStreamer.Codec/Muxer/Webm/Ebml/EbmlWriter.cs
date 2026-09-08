using System;
using System.IO;
using System.Text;

namespace NtStreamer.Codec.Muxer.Webm.Ebml;

/// <summary>
/// Минимальный однопроходный EBML/Matroska-писатель для live-стриминга (WebM в MSE).
/// Порт логики ebml.c из ZLMediaKit media-server. Все размеры пишутся вперёд; для
/// потоковых контейнеров (Segment/Cluster) используется «unknown-size» — без seek.
/// </summary>
internal sealed class EbmlWriter
{
    private readonly MemoryStream _buffer = new();

    public long Length => _buffer.Length;

    /// <summary>Забрать накопленные байты и очистить буфер (для отправки чанка).</summary>
    public byte[] TakeBytes()
    {
        var data = _buffer.ToArray();
        _buffer.SetLength(0);
        return data;
    }

    public byte[] Snapshot() => _buffer.ToArray();

    // ── низкоуровневые примитивы ──

    /// <summary>Пишет ID «как число» big-endian минимальной длины (VINT-маркер уже в значении).</summary>
    private void WriteId(uint id)
    {
        Span<byte> tmp = stackalloc byte[4];
        int len;
        if (id > 0x00FFFFFF) len = 4;
        else if (id > 0x0000FFFF) len = 3;
        else if (id > 0x000000FF) len = 2;
        else len = 1;
        for (int i = 0; i < len; i++)
            tmp[i] = (byte)(id >> (8 * (len - 1 - i)));
        _buffer.Write(tmp[..len]);
    }

    /// <summary>Минимальное число байт под VINT-размер (учёт зарезервированного all-ones).</summary>
    private static int SizeLength(ulong size)
    {
        // Каждая ширина резервирует all-ones под «unknown», поэтому size+1.
        size += 1;
        int bytes = 1;
        while (size >> (bytes * 7) != 0)
            bytes++;
        return bytes;
    }

    /// <summary>VINT-размер: marker-бит 1&lt;&lt;(bytes*7) + значение, big-endian.</summary>
    private void WriteSize(ulong size)
    {
        int bytes = SizeLength(size);
        ulong marked = size | (1UL << (bytes * 7));
        Span<byte> tmp = stackalloc byte[8];
        for (int i = 0; i < bytes; i++)
            tmp[i] = (byte)(marked >> (8 * (bytes - 1 - i)));
        _buffer.Write(tmp[..bytes]);
    }

    private static int UIntLength(ulong value)
    {
        int bytes = 1;
        while (value >> (bytes * 8) != 0)
            bytes++;
        return bytes;
    }

    private void WriteRawBigEndian(ulong value, int bytes)
    {
        Span<byte> tmp = stackalloc byte[8];
        for (int i = 0; i < bytes; i++)
            tmp[i] = (byte)(value >> (8 * (bytes - 1 - i)));
        _buffer.Write(tmp[..bytes]);
    }

    // ── элементы со значением ──

    public void WriteUInt(uint id, ulong value)
    {
        WriteId(id);
        int len = UIntLength(value);
        WriteSize((ulong)len);
        WriteRawBigEndian(value, len);
    }

    public void WriteFloat64(uint id, double value)
    {
        WriteId(id);
        WriteSize(8);
        ulong bits = (ulong)BitConverter.DoubleToInt64Bits(value);
        WriteRawBigEndian(bits, 8);
    }

    public void WriteString(uint id, string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        WriteId(id);
        WriteSize((ulong)bytes.Length);
        _buffer.Write(bytes);
    }

    public void WriteBinary(uint id, ReadOnlySpan<byte> value)
    {
        WriteId(id);
        WriteSize((ulong)value.Length);
        _buffer.Write(value);
    }

    /// <summary>Master-элемент известного размера: собранный payload пишется целиком.</summary>
    public void WriteMaster(uint id, ReadOnlySpan<byte> payload)
    {
        WriteId(id);
        WriteSize((ulong)payload.Length);
        _buffer.Write(payload);
    }

    /// <summary>
    /// Открывает master-элемент с «unknown-size» (all-ones). Для Segment/Cluster в live:
    /// элемент длится до следующего элемента того же/высшего уровня. Seek не нужен.
    /// </summary>
    public void WriteMasterUnknownSize(uint id)
    {
        WriteId(id);
        // Канонический 1-байтный unknown-size (0xFF) корректен для Cluster; для Segment
        // тоже принимается браузерами, но для совместимости даём 8-байтный вариант.
        if (id == MatroskaIds.Segment)
        {
            Span<byte> unknown = stackalloc byte[8] { 0x01, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF };
            _buffer.Write(unknown);
        }
        else
        {
            _buffer.WriteByte(0xFF);
        }
    }

    /// <summary>Записать «сырые» байты (например, начало SimpleBlock, собранное отдельно).</summary>
    public void WriteRaw(ReadOnlySpan<byte> data) => _buffer.Write(data);

    /// <summary>SimpleBlock header для одного кадра: track VINT(1 байт), int16 rel-ts, flags.</summary>
    public void WriteSimpleBlock(int trackNumber, short relativeTimecode, byte flags, ReadOnlySpan<byte> frame)
    {
        // payload = track(1) + relTs(2) + flags(1) + frame
        int payloadLen = 1 + 2 + 1 + frame.Length;
        WriteId(MatroskaIds.SimpleBlock);
        WriteSize((ulong)payloadLen);

        // Track number как 1-байтный VINT (track|0x80); валидно для 1..127.
        _buffer.WriteByte((byte)(trackNumber | 0x80));

        // int16 big-endian относительный таймкод.
        _buffer.WriteByte((byte)((relativeTimecode >> 8) & 0xFF));
        _buffer.WriteByte((byte)(relativeTimecode & 0xFF));

        _buffer.WriteByte(flags);
        _buffer.Write(frame);
    }
}
