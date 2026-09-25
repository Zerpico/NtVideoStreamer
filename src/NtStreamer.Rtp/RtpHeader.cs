using System;
using System.Buffers.Binary;

namespace NtStreamer.Rtp;

/// <summary>
/// Сериализация фиксированного 12-байтового RTP-заголовка (RFC 3550):
/// 
/// Структура:
/// <code>
///  0                   1                   2                   3
///  0 1 2 3 4 5 6 7 8 9 0 1 2 3 4 5 6 7 8 9 0 1 2 3 4 5 6 7 8 9 0 1
/// +-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+
/// |V=2|P|X|  CC   |M|     PT      |       sequence number         |
/// +-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+
/// |                           timestamp                           |
/// +-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+
/// |           synchronization source (SSRC) identifier            |
/// +=+=+=+=+=+=+=+=+=+=+=+=+=+=+=+=+=+=+=+=+=+=+=+=+=+=+=+=+=+=+=+=+
/// </code>
/// V=2, P=0, X=0, CC=0; биты M+PT; sequence number; timestamp; SSRC.
/// CSRC и расширения не поддерживаем - нашему серверу это не нужно.
/// </summary>
public static class RtpHeader
{
    public const int HeaderSize = 12;

    /// <summary>Записать стандартный 12-байтовый RTP-заголовок в начало <paramref name="buffer"/>.</summary>
    public static void Write(
        Span<byte> buffer,
        byte payloadType,
        bool marker,
        ushort sequenceNumber,
        uint timestamp,
        uint ssrc)
    {
        if (buffer.Length < HeaderSize)
            throw new ArgumentException("Buffer too small for RTP header", nameof(buffer));

        // V=2, P=0, X=0, CC=0
        buffer[0] = 0x80;

        // M (1 bit) + PT (7 bit)
        buffer[1] = (byte)((marker ? 0x80 : 0x00) | (payloadType & 0x7F));

        BinaryPrimitives.WriteUInt16BigEndian(buffer.Slice(2, 2), sequenceNumber);
        BinaryPrimitives.WriteUInt32BigEndian(buffer.Slice(4, 4), timestamp);
        BinaryPrimitives.WriteUInt32BigEndian(buffer.Slice(8, 4), ssrc);
    }
}
