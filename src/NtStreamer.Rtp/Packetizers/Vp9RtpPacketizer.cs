using System.Buffers;

namespace NtStreamer.Rtp.Packetizers;

/// <summary>
/// VP9 RTP packetizer.
/// 
/// VP9 payload descriptor (non-flexible mode):
///        0 1 2 3 4 5 6 7
///       +-+-+-+-+-+-+-+-+
///       |I|P|L|F|B|E|V|-| (REQUIRED)
///       +-+-+-+-+-+-+-+-+
///  I:   |M| PICTURE ID  | (RECOMMENDED)
///       +-+-+-+-+-+-+-+-+
///  M:   | EXTENDED PID  | (RECOMMENDED)
///       +-+-+-+-+-+-+-+-+
/// </summary>
public sealed class Vp9RtpPacketizer : RtpPacketizer
{
    private int _pictureId;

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

        // PictureID инкрементится на КАЖДУЮ кодированную картинку (не только keyframe):
        // по нему приёмник отслеживает потери/порядок кадров. Одинаковые PID у inter-кадров
        // ломают reference-management декодера ("Not all references are available").
        _pictureId = (_pictureId + 1) & 0x7FFF;

        // Дескриптор: 1 байт флагов + PictureID (1 байт при PID<=0x7F, иначе 2 байта с M-битом).
        bool extendedPid = _pictureId > 0x7F;
        int descriptorSize = 1 + (extendedPid ? 2 : 1);

        var maxPayload = MaxPayloadSize - RtpHeader.HeaderSize - descriptorSize;
        var offset = 0;
        var isFirst = true;

        while (offset < data.Length)
        {
            var remaining = data.Length - offset;
            var payloadSize = Math.Min(remaining, maxPayload);
            var isLast = (offset + payloadSize == data.Length);

            var totalSize = RtpHeader.HeaderSize + descriptorSize + payloadSize;
            var buffer = ArrayPool<byte>.Shared.Rent(totalSize);

            try
            {
                RtpHeader.Write(
                    buffer.AsSpan(0, RtpHeader.HeaderSize),
                    PayloadType,
                    marker: isLast,
                    sequenceNumber: state.NextSequence(),
                    timestamp: rtpTimestamp,
                    ssrc: state.Ssrc);

                var headerOffset = RtpHeader.HeaderSize;

                // VP9 payload descriptor byte 0
                // I=1 (has PictureID), P=1 if not keyframe, L=0, F=0, B=1 if first, E=1 if last, V=0
                byte flags = 0x80; // I bit (has PictureID)
                if (!isKeyFrame)
                    flags |= 0x40; // P bit (inter picture prediction)
                if (isFirst)
                    flags |= 0x08; // B bit (beginning of layer frame)
                if (isLast)
                    flags |= 0x04; // E bit (ending of layer frame)

                buffer[headerOffset++] = flags;

                if (extendedPid)
                {
                    // M=1: 15-битный PictureID в двух байтах.
                    buffer[headerOffset++] = (byte)(0x80 | ((_pictureId >> 8) & 0x7F));
                    buffer[headerOffset++] = (byte)(_pictureId & 0xFF);
                }
                else
                {
                    // M=0: 7-битный PictureID в одном байте.
                    buffer[headerOffset++] = (byte)(_pictureId & 0x7F);
                }

                data.Slice(offset, payloadSize).CopyTo(buffer.AsSpan(headerOffset));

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
