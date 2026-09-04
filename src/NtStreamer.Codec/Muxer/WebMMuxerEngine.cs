using NtStreamer.Codec.Muxer.Ebml;
using NtStreamer.Core.Abstractions.Codecs;
using NtStreamer.Core.Models;

namespace NtStreamer.Codec.Muxer;

/// <summary>
/// WebM (Matroska) live-муксер: превращает пакеты VP8/VP9/Opus/Vorbis в поток
/// EBML init-сегмент + Cluster'ы, отдаваемый через <see cref="Action{T}"/> (аналог
/// <see cref="Fmp4MuxerEngine"/>). Один пакет = один SimpleBlock; без split на NAL.
/// </summary>
public sealed class WebMMuxerEngine : IWebMMuxerEngine
{
    private sealed class TrackCtx
    {
        public required int TrackNumber { get; init; }
        public required bool IsVideo { get; init; }
    }

    private readonly WebMStreamBuilder _builder;
    private readonly Dictionary<int, TrackCtx> _tracks = new();

    // Общее начало отсчёта — первый PTS (в мс), чтобы таймкоды начинались около нуля.
    private TimeSpan? _epoch;

    // Matroska-треки нумеруются с 1 (0 недопустим).
    private int _nextTrackNumber = 1;

    public WebMMuxerEngine(long targetClusterDurationMs, Action<byte[]> onSegmentReady)
    {
        _builder = new WebMStreamBuilder(onSegmentReady, targetClusterDurationMs);
    }

    public void InitializeTrack(MediaTrack track)
    {
        int trackNumber = _nextTrackNumber++;

        if (track is VideoTrack video)
        {
            var codecId = video.CodecType switch
            {
                CodecType.VP8 => MatroskaIds.CodecVp8,
                CodecType.VP9 => MatroskaIds.CodecVp9,
                _ => null,
            };
            if (codecId is null)
                return;

            // Размеры читаем лениво: у VP8/VP9 они парсятся из первого keyframe, а init-сегмент
            // формируется как раз на первом keyframe — к этому моменту размеры уже известны.
            _builder.AddVideoTrack(trackNumber, codecId, () => (video.Width, video.Height), codecPrivate: null);
            _tracks[track.Index] = new TrackCtx { TrackNumber = trackNumber, IsVideo = true };
        }
        else if (track is AudioTrack audio)
        {
            switch (audio.CodecType)
            {
                case CodecType.OPUS:
                    var opusHead = OpusHeadBuilder.Build(audio.Channels, audio.SampleRate);
                    _builder.AddAudioTrack(
                        trackNumber, MatroskaIds.CodecOpus,
                        audio.Channels, audio.SampleRate, audio.BitsPerSample,
                        codecPrivate: opusHead,
                        seekPreRollNs: OpusHeadBuilder.SeekPreRollNs,
                        codecDelayNs: OpusHeadBuilder.CodecDelayNs());
                    _tracks[track.Index] = new TrackCtx { TrackNumber = trackNumber, IsVideo = false };
                    break;

                case CodecType.VORBIS:
                    // CodecPrivate для Vorbis = xiph-laced extradata трека (как есть).
                    var vorbisPrivate = GetCodecPrivate(track);
                    if (vorbisPrivate is null || vorbisPrivate.Length == 0)
                        return; // без setup-заголовков Vorbis не воспроизвести
                    _builder.AddAudioTrack(
                        trackNumber, MatroskaIds.CodecVorbis,
                        audio.Channels, audio.SampleRate, audio.BitsPerSample,
                        codecPrivate: vorbisPrivate);
                    _tracks[track.Index] = new TrackCtx { TrackNumber = trackNumber, IsVideo = false };
                    break;
            }
        }
    }

    public void ProcessPacket(PooledMediaPacket packet)
    {
        if (!_tracks.TryGetValue(packet.StreamIndex, out var ctx))
            return;

        // Matroska — PTS-based; для VP8/VP9/Opus/Vorbis DTS==PTS.
        var pts = packet.Timestamp;
        _epoch ??= pts;

        long timestampMs = (long)Math.Round((pts - _epoch.Value).TotalMilliseconds);
        if (timestampMs < 0)
            timestampMs = 0;

        _builder.WriteFrame(ctx.TrackNumber, packet.DataMemory.Span, timestampMs, packet.IsKeyPacket, ctx.IsVideo);
    }

    public void Flush() => _builder.Flush();

    public void Dispose() => _builder.Flush();

    /// <summary>
    /// CodecPrivate трека: сейчас переносится через ParameterSets (первый набор).
    /// Для Vorbis это xiph-laced blob из демуксера.
    /// </summary>
    private static byte[]? GetCodecPrivate(MediaTrack track)
    {
        foreach (var ps in track.ParameterSets)
            if (ps is { Length: > 0 })
                return ps;
        return null;
    }
}
