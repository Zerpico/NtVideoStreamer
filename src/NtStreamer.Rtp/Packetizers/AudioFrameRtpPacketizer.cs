using System.Buffers;

namespace NtStreamer.Rtp.Packetizers;

/// <summary>
/// Packetizer for header-less audio payloads that are an integer count of fixed-size frames
/// (G.711, G.722, G.726, GSM, L16): splits an access unit into frame-aligned chunks and advances
/// the RTP timestamp by the samples each chunk carries — unlike video packetizers, audio fragments
/// do NOT share one timestamp. Optionally byte-swaps 16-bit samples to network order (RTP L16 is
/// big-endian, sources are usually PCM_S16LE).
/// </summary>
public sealed class AudioFrameRtpPacketizer : RtpPacketizer
{
    private readonly int _frameBytes;
    private readonly int _samplesPerFrame;
    private readonly bool _swapByteOrder;

    /// <param name="frameBytes">Payload bytes per frame; every RTP packet holds a whole number of frames.</param>
    /// <param name="samplesPerFrame">Timestamp advance per frame in RTP clock units (samples per channel).</param>
    public AudioFrameRtpPacketizer(
        byte payloadType,
        int frameBytes,
        int samplesPerFrame,
        int maxPayloadSize = 1400,
        bool swapByteOrder = false)
        : base(payloadType, maxPayloadSize)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(frameBytes, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(samplesPerFrame, 1);
        if (swapByteOrder && frameBytes % 2 != 0)
            throw new ArgumentException("Byte swapping requires an even frame size.", nameof(frameBytes));

        _frameBytes = frameBytes;
        _samplesPerFrame = samplesPerFrame;
        _swapByteOrder = swapByteOrder;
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

        var maxPayload = MaxPayloadSize - RtpHeader.HeaderSize;
        var framesPerPacket = Math.Max(1, maxPayload / _frameBytes);

        // A trailing partial frame (only possible when the AU is not frame-multiple) rides out in the last packet.
        var totalFrames = (data.Length + _frameBytes - 1) / _frameBytes;

        var offset = 0;
        var frameIndex = 0;

        while (frameIndex < totalFrames)
        {
            var frames = Math.Min(framesPerPacket, totalFrames - frameIndex);
            var payloadSize = Math.Min(frames * _frameBytes, data.Length - offset);
            var isLast = offset + payloadSize >= data.Length;

            var totalSize = RtpHeader.HeaderSize + payloadSize;
            var buffer = ArrayPool<byte>.Shared.Rent(totalSize);
            try
            {
                RtpHeader.Write(
                    buffer.AsSpan(0, RtpHeader.HeaderSize),
                    PayloadType,
                    marker: isLast,
                    sequenceNumber: state.NextSequence(),
                    timestamp: rtpTimestamp + (uint)(frameIndex * _samplesPerFrame),
                    ssrc: state.Ssrc);

                var payload = buffer.AsSpan(RtpHeader.HeaderSize, payloadSize);
                data.Slice(offset, payloadSize).CopyTo(payload);

                if (_swapByteOrder)
                    Swap16(payload);

                emit(buffer.AsSpan(0, totalSize));
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }

            offset += payloadSize;
            frameIndex += frames;
        }
    }

    private static void Swap16(Span<byte> payload)
    {
        for (var i = 0; i + 1 < payload.Length; i += 2)
            (payload[i], payload[i + 1]) = (payload[i + 1], payload[i]);
    }
}
