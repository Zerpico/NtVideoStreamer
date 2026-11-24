using Mp4BoxKit;
using Mp4BoxKit.Codecs;
using NtStreamer.Core.Abstractions.Codecs;
using NtStreamer.Core.Models;
using NtStreamer.Codec.Bitstream;
using NtStreamer.Codec.Media;
using Mp4Codec = Mp4BoxKit.Codec;
using Mp4Flags = Mp4BoxKit.SampleFlags;
using CoreMediaType = NtStreamer.Core.Models.MediaType;
using TimedTextTrack = NtStreamer.Codec.Media.TimedTextTrack;

namespace NtStreamer.Codec.Muxer.Fmp4;

public sealed class Fmp4Muxer : IMseMuxer
{
    private static readonly TimeSpan DefaultCueDuration = TimeSpan.FromSeconds(2);

    // Источники (mkv и др.) иногда дают два соседних кадра с одинаковым DTS; writer
    // сдвигает такой кадр на +1 тик. Больший откат - разрыв таймлайна, он остаётся ошибкой.
    private static readonly TimeSpan MaxDtsCorrection = TimeSpan.FromMilliseconds(100);

    private sealed class TrackCtx
    {
        public required MediaTrack Source { get; init; }
        public required TrackId Id { get; init; }
        public required uint Timescale { get; init; }
        public Queue<(long Start, long Duration, byte[] Payload)> Cues { get; } = new();
        public long EmittedEnd { get; set; }
        public long? LastDts { get; set; }
        public byte[]? LastSample { get; set; }
    }

    private sealed record QueuedPacket(int StreamIndex, byte[]? Data, TimeSpan Pts,
        TimeSpan Dts, TimeSpan? Duration, bool IsKeyFrame);

    private readonly ulong _fragmentMs;
    private readonly Action<byte[]> _onFragmentReady;
    private readonly Dictionary<int, MediaTrack> _sourceTracks = new();
    private readonly Dictionary<int, TrackCtx> _tracks = new();
    private readonly Dictionary<int, object> _sampleProcessors = new();
    private Mp4FragmentedWriter? _writer;
    private TimeSpan? _epoch;
    private TimeSpan _mediaClock;
    private bool _flushed;
    private readonly Queue<QueuedPacket> _startup = new();
    private readonly HashSet<int> _startedTracks = new();
    private long _startupBytes;
    private bool _timelineStarted;

    public Fmp4Muxer(ulong maxFragmentLengthInMs, Action<byte[]> onFragmentReady)
    {
        _fragmentMs = maxFragmentLengthInMs;
        _onFragmentReady = onFragmentReady;
    }

    public void InitializeTrack(MediaTrack track)
    {
        _sourceTracks[track.Index] = track;
        if (track.CodecType == CodecType.MPEG2VIDEO)
        {
            _sampleProcessors[track.Index] = new Mpeg2Track(
                (ushort)Math.Max(0, (track as VideoTrack)?.Width ?? 0),
                (ushort)Math.Max(0, (track as VideoTrack)?.Height ?? 0),
                (uint)Math.Max(1, track.TimebaseDen), 1);
        }
        else if (track.CodecType == CodecType.MPEG4)
        {
            _sampleProcessors[track.Index] = new Mpeg4Track(
                (ushort)Math.Max(0, (track as VideoTrack)?.Width ?? 0),
                (ushort)Math.Max(0, (track as VideoTrack)?.Height ?? 0),
                (uint)Math.Max(1, track.TimebaseDen), 1);
        }
    }

    public string? TryGetCodecString()
    {
        // MIME readiness describes configured tracks, not writer/media readiness.
        var parts = new List<string>(_sourceTracks.Count);
        foreach (var track in _sourceTracks.Values.OrderBy(track => track.Index))
        {
            if (track.MediaType is not (CoreMediaType.Video or CoreMediaType.Audio))
                continue;

            var codec = Fmp4CodecStrings.TryBuild(track);
            if (string.IsNullOrEmpty(codec))
                return null;

            parts.Add(codec);
        }
        return parts.Count == 0 ? null : string.Join(',', parts);
    }

    public void ProcessPacket(PooledMediaPacket packet)
    {
        if (_flushed || !_sourceTracks.TryGetValue(packet.StreamIndex, out var source))
            return;

        source.TryUpdateFromAccessUnit(packet.DataMemory, packet.IsKeyPacket);
        var sourceDts = packet.DecodeTimestamp ?? packet.Timestamp;

        var rawData = packet.DataMemory.ToArray();
        var processedData = ProcessCodecSample(source, rawData, out var detectedKeyFrame);
        var queued = new QueuedPacket(packet.StreamIndex, processedData,
            packet.Timestamp, packet.DecodeTimestamp ?? packet.Timestamp, packet.Duration,
            packet.IsKeyPacket || detectedKeyFrame || DetectRandomAccess(source.CodecType, packet.DataMemory.Span));

        if (!_timelineStarted)
        {
            if (_startup.Count >= 4096 || (processedData?.Length ?? 0) > 32L * 1024 * 1024 - _startupBytes)
                throw new NtStreamer.Core.MediaTimelineException("fMP4 startup buffer exceeded its limit while waiting for selected tracks.");

            _startup.Enqueue(queued);
            _startupBytes += processedData?.Length ?? 0;
            if (source.MediaType is CoreMediaType.Video or CoreMediaType.Audio && processedData is { Length: > 0 })
            {
                _startedTracks.Add(source.Index);
                if (_epoch is null || sourceDts < _epoch)
                    _epoch = sourceDts;
            }

            if (_sourceTracks.Values.Any(track => track.MediaType is CoreMediaType.Video or CoreMediaType.Audio
                && !_startedTracks.Contains(track.Index)))
                return;

            TryInitializeWriter();
            if (_writer is null)
                return;

            _epoch ??= sourceDts;
            _timelineStarted = true;
            while (_startup.TryDequeue(out var pending))
            {
                _startupBytes -= pending.Data?.Length ?? 0;
                ProcessQueued(pending);
            }
            return;
        }

        ProcessQueued(queued);
    }

    public void Flush()
    {
        if (_flushed)
            return;

        _flushed = true;
        if (!_timelineStarted && _startup.Count != 0)
        {
            _startup.Clear();
            _startupBytes = 0;
            throw new NtStreamer.Core.MediaTimelineException(
                "fMP4 input ended before selected tracks and codec configuration were ready.");
        }

        if (_writer is not null)
        {
            PumpSubtitles(TimeSpan.MaxValue);
            _writer.Complete();
        }
    }

    private void TryInitializeWriter()
    {
        if (_writer is not null || _sourceTracks.Count == 0)
            return;

        foreach (var source in _sourceTracks.Values)
        {
            var configuration = CreateConfiguration(source);
            var canCreate = source switch
            {
                VideoTrack video => video.Width > 0 && video.Height > 0 &&
                    (!ConfigurationRequired(source.CodecType) || !configuration.IsEmpty),
                AudioTrack audio => audio.SampleRate > 0 && audio.Channels > 0 &&
                    (source.CodecType == CodecType.AAC || !ConfigurationRequired(source.CodecType) || !configuration.IsEmpty),
                TimedTextTrack => true,
                _ => false
            };
            if (!canCreate)
                return;
        }

        var options = new Mp4FragmentedWriterOptions
        {
            FragmentBoundary = Fmp4FragmentBoundary.TargetDuration,
            TargetFragmentDuration = TimeSpan.FromMilliseconds(Math.Max(1, _fragmentMs)),
            WriteSegmentType = false,
            MaxDtsCorrection = MaxDtsCorrection,
            DurationFollowsDts = true
        };
        var writer = new Mp4FragmentedWriter(options, OnSegmentReady);

        foreach (var source in _sourceTracks.Values.OrderBy(x => x.Index))
        {
            if (!TryAddTrack(writer, source, out var ctx))
            {
                return;
            }
            _tracks.Add(source.Index, ctx);
        }

        _writer = writer;
    }

    private bool TryAddTrack(Mp4FragmentedWriter writer, MediaTrack source, out TrackCtx context)
    {
        var timescale = (uint)Math.Max(1, source.TimebaseDen);
        var config = CreateConfiguration(source);
        TrackId id;

        switch (source)
        {
            case VideoTrack video:
                if (video.Width <= 0 || video.Height <= 0 || ConfigurationRequired(source.CodecType) && config.IsEmpty)
                {
                    context = null!;
                    return false;
                }
                id = writer.AddVideo(new VideoTrackOptions(ToMp4Codec(source.CodecType), video.Width,
                    video.Height, timescale, config));
                break;
            case AudioTrack audio:
                if (audio.SampleRate <= 0 || audio.Channels <= 0 ||
                    source.CodecType != CodecType.AAC && ConfigurationRequired(source.CodecType) && config.IsEmpty)
                {
                    context = null!;
                    return false;
                }
                id = writer.AddAudio(new AudioTrackOptions(ToMp4Codec(source.CodecType), audio.Channels,
                    audio.SampleRate, Math.Max(8, audio.BitsPerSample), timescale, config));
                break;
            case TimedTextTrack text:
                id = writer.AddSubtitle(new SubtitleTrackOptions(Mp4Codec.Tx3g, timescale,
                    Width: text.Width, Height: text.Height, Language: text.Language));
                break;
            default:
                context = null!;
                return false;
        }

        context = new TrackCtx
        {
            Source = source,
            Id = id,
            Timescale = timescale
        };
        return true;
    }

    private ReadOnlyMemory<byte> CreateConfiguration(MediaTrack track)
    {
        var parameters = track.ParameterSets;
        switch (track.CodecType)
        {
            case CodecType.H264 when GetParameterSet(parameters, 7) is { } sps && GetParameterSet(parameters, 8) is { } pps:
                return AvcConfiguration.CreateFromSpsPps(sps, pps);
            case CodecType.HEVC when GetHevcParameterSet(parameters, 32) is { } vps && GetHevcParameterSet(parameters, 33) is { } hsps && GetHevcParameterSet(parameters, 34) is { } hpps:
                return HvcConfiguration.CreateFromParameterSets(vps, hsps, hpps);
            case CodecType.AAC when track is AACTrack aac && aac.AudioSpecificConfig is { } asc:
                return AacConfiguration.CreateEsdsFromAudioSpecificConfig(asc);
            case CodecType.OPUS:
                return OpusConfiguration.CreateDops(
                    (byte)Math.Clamp(track is AudioTrack opus ? opus.Channels : 2, 1, byte.MaxValue),
                    preSkip: 3840,
                    inputSampleRate: 48_000);
            case CodecType.MP3 or CodecType.MP2:
                return EsdsConfiguration.Create(
                    (byte)(track.CodecType == CodecType.MP2 ? 0x69 : 0x6B),
                    streamType: 5);
            case CodecType.VP9:
                return Vp9Configuration.CreateVpcC(
                    profile: (byte)(track is NtStreamer.Codec.Media.Vp9Track vp9 ? vp9.Profile : 0),
                    level: 31,
                    bitDepth: 8,
                    chromaSubsampling: 0,
                    videoFullRange: false);
            case CodecType.AV1:
                return new byte[] { 0x81, 0x00, 0x0C, 0x00 };
            case CodecType.MPEG2VIDEO:
                return _sampleProcessors.GetValueOrDefault(track.Index) is Mpeg2Track mpeg2 && mpeg2.DecoderSpecificInfo is { Length: > 0 } mpeg2Config
                    ? EsdsConfiguration.Create(0x61, 4, mpeg2Config)
                    : ReadOnlyMemory<byte>.Empty;
            case CodecType.MPEG4:
                return _sampleProcessors.GetValueOrDefault(track.Index) is Mpeg4Track mpeg4 && mpeg4.DecoderSpecificInfo is { Length: > 0 } mpeg4Config
                    ? EsdsConfiguration.Create(0x20, 4, mpeg4Config)
                    : ReadOnlyMemory<byte>.Empty;
            case CodecType.VVC:
                return CreateVvcConfiguration(parameters);
            default:
                return ReadOnlyMemory<byte>.Empty;
        }
    }

    private static byte[]? GetParameterSet(IReadOnlyList<byte[]> sets, int type) =>
        sets.FirstOrDefault(x => x.Length > 0 && (x[0] & 0x1f) == type);

    private static byte[]? GetHevcParameterSet(IReadOnlyList<byte[]> sets, int type) =>
        sets.FirstOrDefault(x => x.Length >= 2 && ((x[0] >> 1) & 0x3f) == type);

    private void ProcessQueued(QueuedPacket packet)
    {
        if (_writer is null || !_tracks.TryGetValue(packet.StreamIndex, out var ctx))
        {
            return;
        }

        if (ctx.Source.MediaType == CoreMediaType.Subtitle)
        {
            EnqueueCue(ctx, packet);
            return;
        }

        if (packet.Data is not { Length: > 0 } sampleData)
            return;

        if (packet.Dts > _mediaClock)
            _mediaClock = packet.Dts;

        var dts = ToTicks(packet.Dts - (_epoch ?? TimeSpan.Zero), ctx.Timescale);
        var pts = ToTicks(packet.Pts - (_epoch ?? TimeSpan.Zero), ctx.Timescale);

        // Полный повтор предыдущего кадра (тот же DTS и те же байты) ничего не добавляет.
        if (dts == ctx.LastDts && ctx.LastSample is { } lastSample && lastSample.AsSpan().SequenceEqual(sampleData))
            return;

        // Без длительности writer берёт её из DTS следующего сэмпла: FPS у источников
        // плавает, а номинальная длительность давала дыры в таймлайне MSE.
        int? duration = packet.Duration is { } packetDuration && packetDuration > TimeSpan.Zero
            ? checked((int)Math.Clamp(ToTicks(packetDuration, ctx.Timescale), 1, int.MaxValue))
            : null;
        var flags = packet.IsKeyFrame ? Mp4Flags.KeyFrame : Mp4Flags.None;

        if (ctx.Source.CodecType is CodecType.H264 or CodecType.HEVC)
        {
            var nalus = NalUnitReader.ExtractNalus(sampleData);
            _writer.WriteSampleNalUnits(ctx.Id, nalus, pts, dts, flags, duration);
        }
        else
        {
            _writer.WriteSample(ctx.Id, sampleData, pts, dts, flags, duration);
        }

        ctx.LastDts = dts;
        ctx.LastSample = sampleData;
        PumpSubtitles(SafeSubtitleClock());
    }

    private byte[]? ProcessCodecSample(MediaTrack track, byte[] sample, out bool isRandomAccessPoint)
    {
        isRandomAccessPoint = false;
        switch (_sampleProcessors.GetValueOrDefault(track.Index))
        {
            case Mpeg2Track mpeg2:
                mpeg2.ProcessSample(sample, out var mpeg2Output, out isRandomAccessPoint);
                return mpeg2Output;
            case Mpeg4Track mpeg4:
                mpeg4.ProcessSample(sample, out var mpeg4Output, out isRandomAccessPoint);
                return mpeg4Output;
            default:
                return sample;
        }
    }

    private void EnqueueCue(TrackCtx ctx, QueuedPacket packet)
    {
        if (packet.Data is not { Length: > 0 } cueData)
            return;

        var start = packet.Pts - (_epoch ?? TimeSpan.Zero);
        if (start < TimeSpan.Zero)
            start = TimeSpan.Zero;
        var duration = packet.Duration is { } d && d > TimeSpan.Zero ? d : DefaultCueDuration;
        var payload = ctx.Source is TimedTextTrack { PayloadKind: SubtitlePayloadKind.Tx3gRaw }
            ? cueData
            : Tx3gTrack.Frame(cueData);
        ctx.Cues.Enqueue((ToTicks(start, ctx.Timescale), Math.Max(1, ToTicks(duration, ctx.Timescale)), payload));
        PumpSubtitles(SafeSubtitleClock());
    }

    private TimeSpan SafeSubtitleClock()
    {
        if (_epoch is not { } epoch)
            return TimeSpan.Zero;
        var elapsed = _mediaClock - epoch - TimeSpan.FromMilliseconds(_fragmentMs);
        return elapsed > TimeSpan.Zero ? elapsed : TimeSpan.Zero;
    }

    private void PumpSubtitles(TimeSpan target)
    {
        if (_writer is null)
            return;
        foreach (var ctx in _tracks.Values.Where(x => x.Source.MediaType == CoreMediaType.Subtitle))
        {
            var targetTicks = target == TimeSpan.MaxValue ? long.MaxValue : ToTicks(target, ctx.Timescale);
            while (ctx.Cues.Count > 0 && ctx.Cues.Peek().Start <= targetTicks)
            {
                var cue = ctx.Cues.Dequeue();
                var start = Math.Max(cue.Start, ctx.EmittedEnd);
                if (start > ctx.EmittedEnd)
                    EmitSubtitle(ctx, [0, 0], start - ctx.EmittedEnd);
                var duration = cue.Duration;
                if (ctx.Cues.Count > 0)
                {
                    var nextStart = Math.Max(ctx.Cues.Peek().Start, start);
                    if (nextStart > start)
                        duration = Math.Min(duration, nextStart - start);
                }
                EmitSubtitle(ctx, cue.Payload, Math.Max(1, duration));
            }
            var shortfall = targetTicks - ctx.EmittedEnd;
            if (targetTicks != long.MaxValue && shortfall >= Math.Max(1, (long)(_fragmentMs * ctx.Timescale / 1000)))
                EmitSubtitle(ctx, [0, 0], shortfall);
        }
    }

    private void EmitSubtitle(TrackCtx ctx, byte[] sample, long duration)
    {
        while (duration > 0)
        {
            var chunk = (int)Math.Min(duration, int.MaxValue);
            _writer!.WriteSample(ctx.Id, sample, ctx.EmittedEnd, ctx.EmittedEnd, Mp4Flags.KeyFrame, chunk);
            ctx.EmittedEnd += chunk;
            duration -= chunk;
        }
    }

    private void OnSegmentReady(Fmp4Segment segment)
    {
        if (segment.Kind is Fmp4SegmentKind.Initialization or Fmp4SegmentKind.Media)
            _onFragmentReady(segment.Data.ToArray());
    }

    private static Mp4Codec ToMp4Codec(CodecType codec) => codec switch
    {
        CodecType.H264 => Mp4Codec.H264,
        CodecType.HEVC => Mp4Codec.H265,
        CodecType.VVC => Mp4Codec.Vvc,
        CodecType.AV1 => Mp4Codec.Av1,
        CodecType.VP9 => Mp4Codec.Vp9,
        CodecType.MPEG2VIDEO => Mp4Codec.Mpeg2Video,
        CodecType.MPEG4 => Mp4Codec.Mpeg4Video,
        CodecType.MJPEG => Mp4Codec.Jpeg,
        CodecType.AAC => Mp4Codec.Aac,
        CodecType.OPUS => Mp4Codec.Opus,
        CodecType.MP3 => Mp4Codec.Mp3,
        CodecType.MP2 => Mp4Codec.Mpeg1Audio,
        _ => throw new NotSupportedException($"Codec {codec} cannot be written to fMP4.")
    };

    private static bool ConfigurationRequired(CodecType codec) => codec is
        CodecType.H264 or CodecType.HEVC or CodecType.VVC or CodecType.AV1 or CodecType.VP9 or
        CodecType.MPEG2VIDEO or CodecType.MPEG4 or CodecType.AAC or CodecType.OPUS or CodecType.MP3 or CodecType.MP2;

    private static bool DetectRandomAccess(CodecType codec, ReadOnlySpan<byte> data)
    {
        if (codec == CodecType.H264)
            return NalUnitReader.ExtractNalus(data.ToArray()).Any(n => !n.IsEmpty && (n.Span[0] & 0x1f) == 5);
        if (codec == CodecType.HEVC)
            return NalUnitReader.ExtractNalus(data.ToArray()).Any(n => n.Length >= 2 && ((n.Span[0] >> 1) & 0x3f) is >= 16 and <= 21);
        if (codec == CodecType.VP9)
            return data.Length >= 4 && data[1] == 0x49 && data[2] == 0x83 && data[3] == 0x42;
        return codec is CodecType.AAC or CodecType.OPUS or CodecType.MP3 or CodecType.MP2 or CodecType.MJPEG;
    }

    private static ReadOnlyMemory<byte> CreateVvcConfiguration(IReadOnlyList<byte[]> parameterSets) =>
        parameterSets.Count == 1 && parameterSets[0].Length >= 4 && parameterSets[0][0] == 1
            ? parameterSets[0]
            : ReadOnlyMemory<byte>.Empty;

    private static long ToTicks(TimeSpan value, uint timescale) =>
        checked((long)Math.Round(value.TotalSeconds * timescale));

    public void Dispose()
    {
        try
        {
            // Dispose может означать отмену подписки до готовности треков.
            // Диагностика неполного входа относится только к явному Flush.
            if (!_flushed && _timelineStarted)
                Flush();
        }
        finally
        {
            _flushed = true;
            _startup.Clear();
            _startupBytes = 0;
            _writer?.Dispose();
        }
    }
}
