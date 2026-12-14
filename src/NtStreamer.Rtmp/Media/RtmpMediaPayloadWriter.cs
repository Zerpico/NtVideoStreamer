using NtStreamer.Core.Models;

namespace NtStreamer.Rtmp.Media;

public delegate void RtmpPayloadEmit(byte messageType, uint chunkStreamId, uint timestamp, ReadOnlySpan<byte> payload);

/// <summary>
/// Оркестратор RTMP-подписчика: выбирает упаковщик трека, ведёт общий t0 сессии
/// и передаёт готовое сообщение наружу. Упаковка кодеков - в <see cref="RtmpTrackEncoder"/>.
/// </summary>
public sealed class RtmpMediaPayloadWriter
{
    private readonly RtmpTrackEncoder? _video;
    private readonly RtmpTrackEncoder? _audio;

    private bool _epochSet;
    private TimeSpan _epoch;

    public RtmpMediaPayloadWriter(MediaTrack? videoTrack, MediaTrack? audioTrack)
    {
        _video = videoTrack is null ? null : RtmpTrackEncoder.Create(videoTrack);
        _audio = audioTrack is null ? null : RtmpTrackEncoder.Create(audioTrack);
    }

    public bool Write(PooledMediaPacket packet, RtmpPayloadEmit emit)
    {
        var encoder = Resolve(packet.StreamIndex);
        if (encoder is null)
            return false;

        var mediaTimestamp = encoder.MediaType == MediaType.Video
            ? packet.DecodeTimestamp ?? packet.Timestamp
            : packet.Timestamp;
        EnsureEpoch(mediaTimestamp);

        var compositionTime = encoder.MediaType == MediaType.Video
            ? packet.Timestamp - mediaTimestamp
            : TimeSpan.Zero;

        return encoder.Encode(packet, ToTimestamp(mediaTimestamp), compositionTime, emit);
    }

    private RtmpTrackEncoder? Resolve(int streamIndex)
    {
        if (_video is not null && _video.Track.Index == streamIndex)
            return _video;
        if (_audio is not null && _audio.Track.Index == streamIndex)
            return _audio;
        return null;
    }

    private void EnsureEpoch(TimeSpan timestamp)
    {
        if (_epochSet)
            return;

        _epoch = timestamp;
        _epochSet = true;
    }

    private uint ToTimestamp(TimeSpan timestamp)
    {
        var milliseconds = (long)(timestamp - _epoch).TotalMilliseconds;
        return milliseconds <= 0 ? 0u : (uint)milliseconds;
    }
}
