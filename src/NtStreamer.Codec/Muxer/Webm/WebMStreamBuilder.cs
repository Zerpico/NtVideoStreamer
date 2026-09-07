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

    // Как часто отдавать накопленные SimpleBlock'и открытого Cluster'а (медиавремя, мс).
    // Cluster имеет unknown-size, поэтому его байты можно слать частями, не закрывая его:
    // браузер продолжает наполнять тот же Cluster до заголовка следующего. Это даёт
    // низкую задержку (первый keyframe уходит быстро) и частые сообщения, как во fMP4.
    private const long FlushIntervalMs = 200;

    private readonly Action<byte[]> _onSegment;
    private readonly long _targetClusterDurationMs;
    private readonly List<TrackInfo> _tracks = new();

    private bool _initSent;
    private bool _started;
    private bool _clusterOpen;
    private bool _hasVideoTrack;

    private EbmlWriter? _cluster;
    private long _clusterBaseMs;
    private long _lastFlushMs;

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
        EnsureInit();

        // Если у канала есть видео, поток должен стартовать с видео-keyframe: первый
        // Cluster обязан начинаться с ключевого кадра, иначе браузер не сможет декодировать.
        // До первого keyframe отбрасываем всё (в т.ч. опережающее аудио).
        if (!_started)
        {
            if (_hasVideoTrack && !(isVideo && isKeyFrame))
                return;
            _started = true;
        }

        bool cut = !_clusterOpen
            || (timestampMs - _clusterBaseMs) >= MaxClusterSpanMs
            || (isVideo && isKeyFrame && (timestampMs - _clusterBaseMs) >= _targetClusterDurationMs)
            || (!_hasVideoTrack && (timestampMs - _clusterBaseMs) >= _targetClusterDurationMs);

        if (cut)
            StartCluster(timestampMs);

        long rel = timestampMs - _clusterBaseMs;
        // Клампим в int16 (safety; при нормальной резке не достигается).
        if (rel > short.MaxValue) rel = short.MaxValue;
        if (rel < short.MinValue) rel = short.MinValue;

        byte flags = 0;
        if (isKeyFrame)
            flags |= 0x80; // keyframe

        _cluster!.WriteSimpleBlock(trackNumber, (short)rel, flags, frame);

        // Частичная отдача открытого Cluster'а по медиавремени: снижает задержку и
        // разбивает поток на частые сообщения. Cluster НЕ закрываем.
        if (timestampMs - _lastFlushMs >= FlushIntervalMs)
        {
            EmitPending();
            _lastFlushMs = timestampMs;
        }
    }

    /// <summary>Отдать остаток текущего Cluster'а (при остановке потока).</summary>
    public void Flush()
    {
        EmitPending();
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
        _lastFlushMs = baseMs;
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
