using System.Buffers;

namespace NtStreamer.Rtp.Packetizers;

/// <summary>
/// VP9 RTP packetizer (RFC 9628, non-flexible mode).
///
/// Дескриптор минимальный 1-байтный (I|P|L|F|B|E|V|-): PictureID (I) не передаём - он лишь
/// RECOMMENDED и нестабильно трактуется приёмниками (ffmpeg, VLC). Границы кадра задаём
/// битами B (start) / E (end) и marker. P (0x40) по RFC 9628 = "inter-picture predicted frame":
/// ставим на не-ключевых кадрах, иначе приёмник сочтёт каждый кадр ключевым и потеряет сигнал
/// "ждать ключевой кадр" после потерь пакетов
///        0 1 2 3 4 5 6 7
///       +-+-+-+-+-+-+-+-+
///       |I|P|L|F|B|E|V|-| (REQUIRED)
///       +-+-+-+-+-+-+-+-+
/// </summary>
public sealed class Vp9RtpPacketizer : RtpPacketizer
{
    //TODO: по факту тут куча проблем и не каждый rtsp клиент и плеер нормально поддерживает VP9
    // неплохо бы исправить поддержку, но VP9 не самый популярный формат для rtsp
    private const int Vp9HeaderSize = 1; // только байт флагов

    public Vp9RtpPacketizer(byte payloadType, int maxPayloadSize = 1400)
        : base(payloadType, maxPayloadSize)
    {
    }

    protected override void PacketizeCore(
        ReadOnlyMemory<byte> accessUnit,
        bool isKeyFrame,
        uint rtpTimestamp,
        RtpStreamState state,
        EmitDelegate emit)
    {
        var data = accessUnit.Span;
        if (data.IsEmpty)
            return;

        var maxPayload = MaxPayloadSize - RtpHeader.HeaderSize - Vp9HeaderSize;
        var offset = 0;
        var isFirst = true;

        while (offset < data.Length)
        {
            var remaining = data.Length - offset;
            var payloadSize = System.Math.Min(remaining, maxPayload);
            var isLast = (offset + payloadSize == data.Length);

            var totalSize = RtpHeader.HeaderSize + Vp9HeaderSize + payloadSize;
            var buffer = ArrayPool<byte>.Shared.Rent(totalSize);

            try
            {
                RtpHeader.Write(
                    buffer.AsSpan(0, RtpHeader.HeaderSize),
                    PayloadType,
                    // Marker: 1 на последнем пакете кадра (end of super frame).
                    marker: isLast,
                    sequenceNumber: state.NextSequence(),
                    timestamp: rtpTimestamp,
                    ssrc: state.Ssrc);

                // VP9 payload descriptor byte 0 (I=0, L=0, F=0, V=0):
                //   P (0x40) - inter-кадр (RFC 9628), на ключевом сброшен;
                //   B (0x08) - начало кадра (только на первом пакете),
                //   E (0x04) - конец кадра (только на последнем пакете).
                byte flags = 0;
                if (!isKeyFrame)
                    flags |= 0x40; // P
                if (isFirst)
                    flags |= 0x08; // B
                if (isLast)
                    flags |= 0x04; // E

                buffer[RtpHeader.HeaderSize] = flags;

                data.Slice(offset, payloadSize).CopyTo(buffer.AsSpan(RtpHeader.HeaderSize + Vp9HeaderSize));

                emit(buffer.AsSpan(0, totalSize));
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }

            offset += payloadSize;
            isFirst = false;
        }
    }
}
