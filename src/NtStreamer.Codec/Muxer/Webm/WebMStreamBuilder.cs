using System;
using System.Collections.Generic;
using NtStreamer.Codec.Muxer.Webm.Ebml;

namespace NtStreamer.Codec.Muxer.Webm;

/// <summary>
/// Однопроходный WebM live-муксер (аналог CustomFragmentedMp4Builder, но для Matroska/WebM).
/// Пишет init-сегмент (EBML Header + Segment[unknown] + Info + Tracks) один раз, затем
/// поток Cluster'ов. Используется «unknown-size» для Segment и Cluster — без seek/backpatch.
/// Cluster режется на видео-keyframe (при span ≥ целевой длины) → каждый Cluster начинается
/// с ключевого кадра, что требуется MSE.
/// </summary>
internal sealed class WebMStreamBuilder
{
    private sealed class TrackInfo
    {
        public required int TrackNumber { get; init; }
        public required bool IsVideo { get; init; }
        public required string CodecId { get; init; }
        // Размеры видео читаются лениво (в момент отправки init-сегмента, т.е. на первом
        // keyframe): для VP8/VP9 ширина/высота парсятся из keyframe и к этому моменту известны.
        public Func<(int Width, int Height)>? DimensionsProvider { get; init; }
        public int Channels { get; init; }
        public int SampleRate { get; init; }
        public int BitDepth { get; init; }
        public byte[]? CodecPrivate { get; init; }
        public ulong SeekPreRollNs { get; init; }
        public ulong CodecDelayNs { get; init; }
    }

    private const ulong TimecodeScaleNs = 1_000_000; // 1 тик = 1 мс

    // int16 relative timecode ограничивает длину Cluster'а ~±32с; режем с большим запасом.
    private const long MaxClusterSpanMs = 30_000;

    private readonly Action<byte[]> _onSegment;
    private readonly long _targetClusterDurationMs;
    private readonly List<TrackInfo> _tracks = new();

    private bool _initSent;
    private bool _started;
    private bool _clusterOpen;
    private bool _hasVideoTrack;

    private EbmlWriter? _cluster;
    private long _clusterBaseMs;

    // MSE/Chromium отвергает WebM-кластер, где SimpleBlock'и идут не по возрастанию времени,
    // а демуксер отдаёт пакеты в порядке хранения (Matroska допускает перестановки). Поэтому
    // блоки буферизуются и сбрасываются в кластер отсортированными по PTS, с окном
    // переупорядочивания; слишком опоздавшие клампятся, чтобы монотонность не сломалась.
    private sealed class PendingFrame
    {
        public required int TrackNumber { get; init; }
        public required long TimestampMs { get; init; }
        public required bool IsVideo { get; init; }
        public required bool IsKeyFrame { get; init; }
        public required byte[] Frame { get; init; }
    }

    // Насколько ждать перед отдачей блока, чтобы собрать и переставить соседние audio/video.
    private const long ReorderWindowMs = 200;

    // Как часто отдавать накопленные байты открытого кластера (не на каждый кадр).
    private const long EmitIntervalMs = 200;

    private readonly List<PendingFrame> _pending = new();
    private long _maxSeenMs = long.MinValue;
    private long _lastEmitMs = long.MinValue;
    private long _lastWrittenMs = long.MinValue;

    public WebMStreamBuilder(Action<byte[]> onSegment, long targetClusterDurationMs = 1000)
    {
        _onSegment = onSegment;
        _targetClusterDurationMs = Math.Max(1, targetClusterDurationMs);
    }

    public void AddVideoTrack(int trackNumber, string codecId, Func<(int Width, int Height)> dimensionsProvider, byte[]? codecPrivate)
    {
        _tracks.Add(new TrackInfo
        {
            TrackNumber = trackNumber,
            IsVideo = true,
            CodecId = codecId,
            DimensionsProvider = dimensionsProvider,
            CodecPrivate = codecPrivate,
        });
        _hasVideoTrack = true;
    }

    public void AddAudioTrack(
        int trackNumber, string codecId, int channels, int sampleRate, int bitDepth,
        byte[]? codecPrivate, ulong seekPreRollNs = 0, ulong codecDelayNs = 0)
    {
        _tracks.Add(new TrackInfo
        {
            TrackNumber = trackNumber,
            IsVideo = false,
            CodecId = codecId,
            Channels = channels,
            SampleRate = sampleRate,
            BitDepth = bitDepth,
            CodecPrivate = codecPrivate,
            SeekPreRollNs = seekPreRollNs,
            CodecDelayNs = codecDelayNs,
        });
    }

    /// <summary>
    /// Записать один кадр. <paramref name="timestampMs"/> — абсолютный PTS в мс.
    /// </summary>
    public void WriteFrame(int trackNumber, ReadOnlySpan<byte> frame, long timestampMs, bool isKeyFrame, bool isVideo)
    {
        // Если у канала есть видео, поток должен стартовать с видео-keyframe: первый
        // Cluster обязан начинаться с ключевого кадра, иначе браузер не сможет декодировать.
        // До первого keyframe отбрасываем всё (в т.ч. опережающее аудио). Init-сегмент здесь
        // ещё НЕ отдаём: размеры видео (PixelWidth/Height) парсятся из keyframe, и выпущенный
        // заранее Tracks с 0x0 браузер отвергнет, отсоединив SourceBuffer.
        var first = !_started;
        if (!_started)
        {
            if (_hasVideoTrack && !(isVideo && isKeyFrame))
                return;
            _started = true;
        }

        _pending.Add(new PendingFrame
        {
            TrackNumber = trackNumber,
            TimestampMs = timestampMs,
            IsVideo = isVideo,
            IsKeyFrame = isKeyFrame,
            Frame = frame.ToArray(),
        });

        if (timestampMs > _maxSeenMs)
            _maxSeenMs = timestampMs;

        // Переупорядочивание нужно только при нескольких треках: одиночный трек приходит
        // монотонно. Первый кадр (видео-keyframe) отдаём сразу — он минимальный по времени,
        // а дальше держим окно, чтобы переставить соседние audio/video.
        var threshold = _tracks.Count <= 1
            ? long.MaxValue
            : (first ? timestampMs : _maxSeenMs - ReorderWindowMs);
        Drain(threshold);
    }

    /// <summary>Отдать остаток буфера и текущего Cluster'а (при остановке потока).</summary>
    public void Flush() => Drain(long.MaxValue, forceEmit: true);

    /// <summary>
    /// Записать в кластер все буферизованные блоки с временем &lt;= <paramref name="threshold"/>
    /// в порядке возрастания PTS. Функция держит общий таймлайн кластеров монотонным.
    /// Отдача в сокет идёт не на каждый кадр, а по интервалу (или при срезе кластера).
    /// </summary>
    private void Drain(long threshold, bool forceEmit = false)
    {
        if (_pending.Count == 0)
        {
            if (forceEmit)
                EmitPending();
            return;
        }

        EnsureInit();

        _pending.Sort(static (a, b) => a.TimestampMs.CompareTo(b.TimestampMs));

        var written = 0;
        while (written < _pending.Count && _pending[written].TimestampMs <= threshold)
        {
            WriteSingle(_pending[written]);
            written++;
        }

        if (written == 0)
        {
            if (forceEmit)
                EmitPending();
            return;
        }

        _pending.RemoveRange(0, written);

        if (forceEmit || _maxSeenMs >= _lastEmitMs + EmitIntervalMs)
        {
            EmitPending();
            _lastEmitMs = _maxSeenMs;
        }
    }

    private void WriteSingle(PendingFrame p)
    {
        // Safety net: при экстремальном запаздывании блок всё равно не должен «уехать назад».
        var ts = Math.Max(p.TimestampMs, _lastWrittenMs);

        bool cut = !_clusterOpen
            || (ts - _clusterBaseMs) >= MaxClusterSpanMs
            || (p.IsVideo && p.IsKeyFrame && (ts - _clusterBaseMs) >= _targetClusterDurationMs)
            || (!_hasVideoTrack && (ts - _clusterBaseMs) >= _targetClusterDurationMs);

        if (cut)
            StartCluster(ts);

        long rel = ts - _clusterBaseMs;
        if (rel > short.MaxValue) rel = short.MaxValue;
        if (rel < short.MinValue) rel = short.MinValue;

        byte flags = 0;
        if (p.IsKeyFrame)
            flags |= 0x80; // keyframe

        _cluster!.WriteSimpleBlock(p.TrackNumber, (short)rel, flags, p.Frame);
        _lastWrittenMs = ts;
    }

    private void EnsureInit()
    {
        if (_initSent)
            return;

        var w = new EbmlWriter();
        WriteEbmlHeader(w);
        // Segment открывается с unknown-size и НЕ закрывается — длится всю трансляцию.
        w.WriteMasterUnknownSize(MatroskaIds.Segment);
        WriteInfo(w);
        WriteTracks(w);

        _onSegment(w.TakeBytes());
        _initSent = true;
    }

    private void StartCluster(long baseMs)
    {
        // Дописать остаток предыдущего Cluster'а перед началом нового.
        EmitPending();

        _cluster = new EbmlWriter();
        _cluster.WriteMasterUnknownSize(MatroskaIds.Cluster);
        _cluster.WriteUInt(MatroskaIds.Timestamp, (ulong)Math.Max(0, baseMs));
        _clusterBaseMs = baseMs;
        _clusterOpen = true;
    }

    /// <summary>
    /// Отдать накопленные байты открытого Cluster'а (заголовок + блоки с прошлой отдачи).
    /// Cluster остаётся открытым: следующие блоки допишутся в тот же (unknown-size).
    /// </summary>
    private void EmitPending()
    {
        if (!_clusterOpen || _cluster is null)
            return;

        var bytes = _cluster.TakeBytes();
        if (bytes.Length > 0)
            _onSegment(bytes);
    }

    private static void WriteEbmlHeader(EbmlWriter w)
    {
        var header = new EbmlWriter();
        header.WriteUInt(MatroskaIds.EbmlVersion, 1);
        header.WriteUInt(MatroskaIds.EbmlReadVersion, 1);
        header.WriteUInt(MatroskaIds.EbmlMaxIdLength, 4);
        header.WriteUInt(MatroskaIds.EbmlMaxSizeLength, 8);
        header.WriteString(MatroskaIds.DocType, "webm");
        header.WriteUInt(MatroskaIds.DocTypeVersion, 4);
        header.WriteUInt(MatroskaIds.DocTypeReadVersion, 2);
        w.WriteMaster(MatroskaIds.EbmlHeader, header.Snapshot());
    }

    private static void WriteInfo(EbmlWriter w)
    {
        var info = new EbmlWriter();
        info.WriteUInt(MatroskaIds.TimecodeScale, TimecodeScaleNs);
        info.WriteString(MatroskaIds.MuxingApp, "NtVideoStreamer");
        info.WriteString(MatroskaIds.WritingApp, "NtVideoStreamer");

        var uid = new byte[16];
        Random.Shared.NextBytes(uid);
        info.WriteBinary(MatroskaIds.SegmentUid, uid);

        // Duration для live не пишем.
        w.WriteMaster(MatroskaIds.Info, info.Snapshot());
    }

    private void WriteTracks(EbmlWriter w)
    {
        var tracks = new EbmlWriter();
        foreach (var t in _tracks)
            WriteTrackEntry(tracks, t);
        w.WriteMaster(MatroskaIds.Tracks, tracks.Snapshot());
    }

    private static void WriteTrackEntry(EbmlWriter tracks, TrackInfo t)
    {
        var e = new EbmlWriter();
        e.WriteUInt(MatroskaIds.TrackNumber, (ulong)t.TrackNumber);
        e.WriteUInt(MatroskaIds.TrackUid, (ulong)t.TrackNumber);
        e.WriteUInt(MatroskaIds.TrackType, t.IsVideo ? MatroskaIds.TrackTypeVideo : MatroskaIds.TrackTypeAudio);
        e.WriteString(MatroskaIds.CodecId, t.CodecId);
        e.WriteUInt(MatroskaIds.FlagLacing, 0);

        if (!t.IsVideo && t.CodecDelayNs > 0)
            e.WriteUInt(MatroskaIds.CodecDelay, t.CodecDelayNs);
        if (!t.IsVideo && t.SeekPreRollNs > 0)
            e.WriteUInt(MatroskaIds.SeekPreRoll, t.SeekPreRollNs);

        if (t.CodecPrivate is { Length: > 0 })
            e.WriteBinary(MatroskaIds.CodecPrivate, t.CodecPrivate);

        if (t.IsVideo)
        {
            var (width, height) = t.DimensionsProvider?.Invoke() ?? (0, 0);
            var v = new EbmlWriter();
            v.WriteUInt(MatroskaIds.PixelWidth, (ulong)Math.Max(0, width));
            v.WriteUInt(MatroskaIds.PixelHeight, (ulong)Math.Max(0, height));
            e.WriteMaster(MatroskaIds.Video, v.Snapshot());
        }
        else
        {
            var a = new EbmlWriter();
            a.WriteUInt(MatroskaIds.Channels, (ulong)Math.Max(1, t.Channels));
            a.WriteFloat64(MatroskaIds.SamplingFrequency, t.SampleRate > 0 ? t.SampleRate : 48000);
            if (t.BitDepth > 0)
                a.WriteUInt(MatroskaIds.BitDepth, (ulong)t.BitDepth);
            e.WriteMaster(MatroskaIds.Audio, a.Snapshot());
        }

        tracks.WriteMaster(MatroskaIds.TrackEntry, e.Snapshot());
    }
}
