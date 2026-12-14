using NtStreamer.Codec.Media;
using NtStreamer.Core.Models;
using NtStreamer.Rtmp.Protocol;

namespace NtStreamer.Rtmp.Media.Encoders;

/// <summary>MP3 в классическом FLV: SoundFormat 2, без sequence header.</summary>
internal sealed class Mp3PayloadEncoder : RtmpAudioEncoder
{
    private const byte Mp3SoundFormat = 2;

    private readonly Mp3Track _track;

    public Mp3PayloadEncoder(Mp3Track track) : base(track) => _track = track;

    protected override bool EncodeCore(PooledMediaPacket packet, uint timestamp, RtmpPayloadEmit emit)
    {
        if (packet.CodecType != CodecType.MP3)
            return false;

        var data = packet.Data;
        var total = 1 + data.Length;
        if (total > MaxPayloadSize)
            return false;

        EmitPooled(RtmpMessageType.Audio, AudioChunkStreamId, timestamp, total, data, (span, source) =>
        {
            span[0] = (byte)((Mp3SoundFormat << 4) | (RateIndex(_track.SampleRate) << 2) | (1 << 1)
                | (_track.Channels > 1 ? 1 : 0));
            source.CopyTo(span[1..]);
        }, emit);

        return true;
    }

    private static int RateIndex(int sampleRate) => sampleRate switch
    {
        >= 44100 => 3,
        >= 22050 => 2,
        >= 11025 => 1,
        _ => 0
    };
}
