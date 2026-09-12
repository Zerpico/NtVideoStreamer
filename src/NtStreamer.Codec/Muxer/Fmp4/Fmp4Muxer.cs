using SharpMP4.Builders;
using SharpMP4.Tracks;
using NtStreamer.Core.Abstractions.Codecs;
using NtStreamer.Core.Models;
using NtStreamer.Codec.Bitstream;

// Имена треков совпадают в NtStreamer.Codec.Media и SharpMP4.Tracks, поэтому здесь
// подтягиваем из Media только то, что действительно нужно, по псевдониму.
using TimedTextTrack = NtStreamer.Codec.Media.TimedTextTrack;

namespace NtStreamer.Codec.Muxer.Fmp4;

public sealed class Fmp4Muxer : IMseMuxer
{
    private const double FallbackFps = 25.0;

    /// <summary> Сколько показывать реплику, если источник не сообщил длительность. </summary>
    private static readonly TimeSpan DefaultCueDuration = TimeSpan.FromSeconds(2);

    private sealed class TrackCtx
    {
        public required uint TrackId { get; init; }
        public required MediaType MediaType { get; init; }
        public required CodecType CodecType { get; init; }
        public required uint Timescale { get; init; }
        public required int NominalSampleDuration { get; init; }
        public required ITrack Track { get; init; }
        public Queue<(TimeSpan Dts, TimeSpan Pts)> PendingTimings { get; } = new();

        /// <summary> Только для субтитров: реплики, ещё не выданные в билдер. </summary>
        public Queue<(long StartTicks, long DurationTicks, byte[] Payload)> PendingCues { get; } = new();

        /// <summary>
        /// Только для субтитров: до какой отметки на шкале трека уже выданы сэмплы.
        /// Текстовая дорожка обязана быть непрерывной, поэтому это и позиция следующего сэмпла.
        /// </summary>
        public long EmittedEnd { get; set; }
    }

    private readonly FragmentedBlobOutput _output;
    private readonly CustomFragmentedMp4Builder _builder;
    private readonly Dictionary<int, TrackCtx> _tracks = new();
    private readonly Action<byte[]> _onFragmentReady;
    private readonly ulong _maxFragmentLengthInMs;

    /// <summary>
    /// Исходные треки в порядке добавления — из них лениво строится codec-строка для MSE
    /// (у live-источников SPS/профиль появляются позже момента InitializeTrack).
    /// </summary>
    private readonly List<MediaTrack> _mediaTracks = new(2);

    /// <summary>
    /// Общее начало отсчёта — DTS самого первого пакета. Билдер копит время каждого трека
    /// с нуля, поэтому позиции субтитровых сэмплов надо считать от той же точки, иначе
    /// текст разъедется с видео.
    /// </summary>
    private TimeSpan? _epoch;

    /// <summary> Последний известный DTS не-субтитровых треков — часы для подкачки текста. </summary>
    private TimeSpan _mediaClock;

    public Fmp4Muxer(ulong maxFragmentLengthInMs, Action<byte[]> onFragmentReady)
    {
        _onFragmentReady = onFragmentReady;
        _maxFragmentLengthInMs = maxFragmentLengthInMs;
        _output = new FragmentedBlobOutput();
        _output.OnFragmentReady += OnFragmentReady;
        _builder = new CustomFragmentedMp4Builder(_output, maxFragmentLengthInMs);
    }

    public void InitializeTrack(MediaTrack track)
    {
        var timescale = (uint)Math.Max(1, track.TimebaseDen);
        ITrack? sharpTrack = null;

        if (track is VideoTrack videoTrack)
        {
            var fps = videoTrack.FrameRate > 0 ? videoTrack.FrameRate : FallbackFps;
            var defaultSampleDuration = (int)Math.Round(timescale / fps);

            sharpTrack = videoTrack.CodecType switch
            {
                CodecType.H264 => new H264Track(timescale, defaultSampleDuration),
                CodecType.HEVC => new H265Track(timescale, defaultSampleDuration),
                CodecType.VVC => new H266Track(timescale, defaultSampleDuration),
                CodecType.AV1 => new AV1Track(timescale, defaultSampleDuration),
                CodecType.MJPEG => new MjpegTrack(
                    videoTrack.Width > 0 ? (ushort)videoTrack.Width : (ushort)0,
                    videoTrack.Height > 0 ? (ushort)videoTrack.Height : (ushort)0,
                    timescale,
                    defaultSampleDuration),
                CodecType.VP9 => new Vp9Track(
                    videoTrack.Width > 0 ? (ushort)videoTrack.Width : (ushort)0,
                    videoTrack.Height > 0 ? (ushort)videoTrack.Height : (ushort)0,
                    timescale,
                    defaultSampleDuration),
                CodecType.MPEG2VIDEO => new Mpeg2Track(
                    videoTrack.Width > 0 ? (ushort)videoTrack.Width : (ushort)0,
                    videoTrack.Height > 0 ? (ushort)videoTrack.Height : (ushort)0,
                    timescale,
                    defaultSampleDuration),
                CodecType.MPEG4 => new Mpeg4Track(
                    videoTrack.Width > 0 ? (ushort)videoTrack.Width : (ushort)0,
                    videoTrack.Height > 0 ? (ushort)videoTrack.Height : (ushort)0,
                    timescale,
                    defaultSampleDuration),
                _ => null
            };
        }
        else if (track is AudioTrack audioTrack)
        {
            sharpTrack = audioTrack.CodecType switch
            {
                CodecType.AAC => new AACTrack(
                    (byte)Math.Max(1, audioTrack.Channels),
                    timescale,
                    (ushort)Math.Max(8, audioTrack.BitsPerSample)),
                CodecType.OPUS => CreateOpusTrack(audioTrack),
                // MPEG audio (MP3/MP2) shares the "mp4a"/OTI 0x6B sample entry.
                CodecType.MP3 or CodecType.MP2 => new Mp3MuxTrack(
                    (byte)Math.Max(1, audioTrack.Channels),
                    Math.Max(8000u, (uint)audioTrack.SampleRate)),
                _ => null
            };
        }
        else if (track is SubtitleTrack subtitleTrack)
        {
            sharpTrack = CreateSubtitleTrack(subtitleTrack, timescale);
        }

        if (sharpTrack == null)
            return;

        foreach (var parameterSet in track.ParameterSets)
        {
            sharpTrack.ProcessSample(parameterSet, out _, out _);
        }

        _builder.AddTrack(sharpTrack);

        _tracks[track.Index] = new TrackCtx
        {
            TrackId = sharpTrack.TrackID,
            MediaType = track.MediaType,
            CodecType = track.CodecType,
            Timescale = Math.Max(1u, sharpTrack.Timescale),
            NominalSampleDuration = Math.Max(1, sharpTrack.DefaultSampleDuration),
            Track = sharpTrack
        };

        // Субтитры в MSE codec-строку не входят.
        if (track.MediaType is MediaType.Video or MediaType.Audio)
            _mediaTracks.Add(track);
    }

    /// <summary>
    /// RFC 6381 codec-строка для mime (например "avc1.42c01e,mp4a.40.2"). Строится лениво:
    /// у live-источников профиль/SPS появляются позже подписки. Возвращает null, пока не
    /// удалось определить ни один кодек.
    /// </summary>
    public string? TryGetCodecString()
    {
        var parts = new List<string>(_mediaTracks.Count);
        foreach (var track in _mediaTracks)
        {
            var s = Fmp4CodecStrings.TryBuild(track);
            if (!string.IsNullOrEmpty(s))
                parts.Add(s!);
        }
        return parts.Count > 0 ? string.Join(",", parts) : null;
    }

    private static ITrack CreateOpusTrack(AudioTrack audioTrack)
        => new OpusMuxTrack((byte)Math.Max(1, audioTrack.Channels));

    private static ITrack? CreateSubtitleTrack(SubtitleTrack track, uint timescale)
    {
        if (track is not TimedTextTrack timedText)
            return null;

        var sharpTrack = new Tx3gTrack(
            timescale,
            (int)Math.Max(1, timescale * DefaultCueDuration.TotalSeconds),
            timedText.PayloadKind,
            timedText.Width > 0 ? (ushort)timedText.Width : (ushort)0,
            timedText.Height > 0 ? (ushort)timedText.Height : (ushort)0);

        sharpTrack.Language = timedText.Language;
        return sharpTrack;
    }

    public void ProcessPacket(PooledMediaPacket packet)
    {
        if (!_tracks.TryGetValue(packet.StreamIndex, out var ctx))
            return;

        var packetDts = packet.DecodeTimestamp ?? packet.Timestamp;
        _epoch ??= ctx.MediaType == MediaType.Subtitle ? packet.Timestamp : packetDts;

        if (ctx.MediaType == MediaType.Subtitle)
        {
            EnqueueCue(ctx, packet);
            return;
        }

        if (packetDts > _mediaClock)
            _mediaClock = packetDts;

        if (ctx.MediaType == MediaType.Video)
        {
            var pts = packet.Timestamp;
            var dts = packet.DecodeTimestamp ?? pts;
            ctx.PendingTimings.Enqueue((dts, pts));

            // Only NAL-container codecs are split into per-NAL samples. MPEG-2/4 elementary
            // streams must keep their start codes — each access unit goes out as one sample.
            if (ctx.CodecType == CodecType.H264 || ctx.CodecType == CodecType.HEVC || ctx.CodecType == CodecType.VVC)
            {
                foreach (var nal in NalUnitReader.ExtractNalus(packet.DataMemory))
                {
                    ctx.Track.ProcessSample(nal.ToArray(), out var processedSample, out var isRandomAccessPoint);
                    if (processedSample == null)
                        continue;

                    var (duration, compositionOffset) = DequeueSampleTiming(ctx);
                    _builder.ProcessRawSample(ctx.TrackId, processedSample, duration, isRandomAccessPoint, compositionOffset);
                }
            }
            else
            {
                ctx.Track.ProcessSample(packet.DataMemory.ToArray(), out var processedSample, out var isRandomAccessPoint);
                if (processedSample != null)
                {
                    var (duration, compositionOffset) = DequeueSampleTiming(ctx);
                    _builder.ProcessRawSample(ctx.TrackId, processedSample, duration, isRandomAccessPoint, compositionOffset);
                }
                else if (ctx.PendingTimings.Count > 0)
                {
                    // Track dropped the access unit (pure configuration packet) — drain its
                    // timing entry so the queue stays aligned with produced samples.
                    ctx.PendingTimings.Dequeue();
                }
            }
        }
        else
        {
            ctx.Track.ProcessSample(packet.DataMemory.ToArray(), out var processedSample, out var isRandomAccessPoint);
            if (processedSample != null)
            {
                _builder.ProcessRawSample(ctx.TrackId, processedSample, -1, isRandomAccessPoint);
            }
        }

        PumpSubtitles(SafeSubtitleClock());
    }

    public void Flush()
    {
        // Дотягиваем текст до конца последней реплики, иначе она осталась бы в очереди.
        PumpSubtitles(TimeSpan.MaxValue);
        _builder.FinalizeMedia();
    }

    // ─────────────────────────── субтитры ───────────────────────────

    private void EnqueueCue(TrackCtx ctx, PooledMediaPacket packet)
    {
        if (packet.DataLength == 0)
            return;

        var start = packet.Timestamp - (_epoch ?? TimeSpan.Zero);
        if (start < TimeSpan.Zero)
            start = TimeSpan.Zero;

        var duration = packet.Duration is { } d && d > TimeSpan.Zero ? d : DefaultCueDuration;

        ctx.Track.ProcessSample(packet.DataMemory.ToArray(), out var sample, out _);
        if (sample == null || sample.Length == 0)
            return;

        ctx.PendingCues.Enqueue((
            ToTimescale64(start, ctx.Timescale),
            Math.Max(1, ToTimescale64(duration, ctx.Timescale)),
            sample));
    }

    /// <summary>
    /// До какой отметки безопасно достраивать текстовую дорожку. Отстаём от медиачасов на
    /// длину фрагмента: реплика может прийти чуть позже видеокадра, на который она попадает,
    /// и должна успеть в ещё не записанный фрагмент.
    /// </summary>
    private TimeSpan SafeSubtitleClock()
    {
        if (_epoch is not { } epoch)
            return TimeSpan.Zero;

        var elapsed = _mediaClock - epoch - TimeSpan.FromMilliseconds(_maxFragmentLengthInMs);
        return elapsed > TimeSpan.Zero ? elapsed : TimeSpan.Zero;
    }

    /// <summary>
    /// Достроить текстовые дорожки до отметки <paramref name="target"/>: выдать в билдер
    /// созревшие реплики, а промежутки между ними закрыть пустыми сэмплами. Разрывов в
    /// текстовой дорожке быть не должно — именно эта плотность и не даёт разрежённому треку
    /// затормозить выдачу фрагментов видео и звука.
    /// </summary>
    private void PumpSubtitles(TimeSpan target)
    {
        foreach (var ctx in _tracks.Values)
        {
            if (ctx.MediaType != MediaType.Subtitle)
                continue;

            long targetTicks = target == TimeSpan.MaxValue
                ? long.MaxValue
                : ToTimescale64(target, ctx.Timescale);

            while (ctx.PendingCues.Count > 0 && ctx.PendingCues.Peek().StartTicks <= targetTicks)
            {
                var cue = ctx.PendingCues.Dequeue();

                // Опоздавшая реплика: её начало уже проехали — показываем с текущей отметки.
                var start = Math.Max(cue.StartTicks, ctx.EmittedEnd);
                if (start > ctx.EmittedEnd)
                    EmitSubtitleSample(ctx, Tx3gTrack.EmptySample, start - ctx.EmittedEnd);

                var duration = cue.DurationTicks;

                // Перекрытие: tx3g показывает ровно один сэмпл за раз, поэтому предыдущую
                // реплику обрезаем по началу следующей.
                if (ctx.PendingCues.Count > 0)
                {
                    var nextStart = Math.Max(ctx.PendingCues.Peek().StartTicks, start);
                    if (nextStart > start)
                        duration = Math.Min(duration, nextStart - start);
                }

                EmitSubtitleSample(ctx, cue.Payload, Math.Max(1, duration));
            }

            if (targetTicks == long.MaxValue)
                continue;

            // Паузу закрываем одним сэмплом на фрагмент, а не одним на видеокадр: перед
            // самой репликой отставание всё равно добирается точно (выше), поэтому здесь
            // спешить некуда, а лишние сэмплы только раздувают trun.
            var shortfall = targetTicks - ctx.EmittedEnd;
            if (shortfall >= FragmentTicks(ctx))
                EmitSubtitleSample(ctx, Tx3gTrack.EmptySample, shortfall);
        }
    }

    /// <summary>Длина одного фрагмента на шкале трека, минимум один тик.</summary>
    private long FragmentTicks(TrackCtx ctx) =>
        Math.Max(1, (long)(_maxFragmentLengthInMs * ctx.Timescale / 1000));

    private void EmitSubtitleSample(TrackCtx ctx, byte[] sample, long durationTicks)
    {
        if (durationTicks <= 0)
            return;

        // Длительность сэмпла в trun — 32-битная, поэтому длинную паузу режем на куски.
        while (durationTicks > 0)
        {
            var chunk = (int)Math.Min(durationTicks, int.MaxValue);
            _builder.ProcessRawSample(ctx.TrackId, sample, chunk, isRandomAccessPoint: true, compositionTimeOffset: 0);
            ctx.EmittedEnd += chunk;
            durationTicks -= chunk;
        }
    }

    // ─────────────────────────── общее ───────────────────────────

    private static (int Duration, int CompositionOffset) DequeueSampleTiming(TrackCtx ctx)
    {
        if (ctx.PendingTimings.Count == 0)
            return (ctx.NominalSampleDuration, 0);

        var sample = ctx.PendingTimings.Dequeue();

        var duration = ctx.NominalSampleDuration;
        if (ctx.PendingTimings.Count > 0)
        {
            var next = ctx.PendingTimings.Peek();
            var ticks = ToTimescale(next.Dts - sample.Dts, ctx.Timescale);
            if (ticks > 0)
                duration = ticks;
        }

        var compositionOffset = Math.Max(0, ToTimescale(sample.Pts - sample.Dts, ctx.Timescale));
        return (duration, compositionOffset);
    }

    private static int ToTimescale(TimeSpan value, uint timescale) =>
        (int)Math.Round(value.TotalSeconds * timescale);

    private static long ToTimescale64(TimeSpan value, uint timescale) =>
        (long)Math.Round(value.TotalSeconds * timescale);

    private void OnFragmentReady(object? sender, FragmentBlobEventArgs e)
    {
        _onFragmentReady(e.Data);
    }

    public void Dispose()
    {
        _output.OnFragmentReady -= OnFragmentReady;
        _output.Dispose();
    }
}
