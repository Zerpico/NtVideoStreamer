using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NtStreamer.Core.Configuration;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Models;
using NtStreamer.Telemetry;
using NtStreamer.Telemetry.Channels;
using NtStreamer.Telemetry.Configuration;
using NtStreamer.Telemetry.Diagnostics;

namespace NtStreamer.Application.Services;

public sealed class MediaChannel : IMediaChannel, IPublishingChannel, IChannelMetricsData, IDisposable
{
    private readonly ILogger _logger;
    private readonly ConcurrentDictionary<string, IMediaSubscriber> _subscribers = new();
    private readonly CommonConfig _options;
    private readonly TelemetryConfig _telemetryConfig;
    private MediaTrack[] _tracks = Array.Empty<MediaTrack>();
    private GopCache? _gopCache;
    private IMediaSubscriber[] _subscribersSnapshot = Array.Empty<IMediaSubscriber>();
    private int _snapshotDirty;
    private readonly ParallelOptions _parallelOptions;
    private readonly int _parallelThreshold;
    private readonly int _slowPublishWarningMs;
    private volatile bool _disposed;
    private long _publishedPackets;
    private long _slowPublishes;
    private long _sequence;

    private long[] _trackBytes = Array.Empty<long>();
    private long[] _trackPackets = Array.Empty<long>();
    private BitrateCalculator[] _trackBitrateCalculators = Array.Empty<BitrateCalculator>();
    private int[] _streamIndexToTrackIndex = Array.Empty<int>();

    internal MediaChannel(string path, CommonConfig options, TelemetryConfig? telemetryConfig = null, ILogger? logger = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentNullException.ThrowIfNull(options);
        Path = path;
        _options = options;
        _telemetryConfig = telemetryConfig ?? new TelemetryConfig();
        _logger = logger ?? NullLogger.Instance;
        _parallelThreshold = _options.ParallelFanoutThreshold <= 0 ? int.MaxValue : _options.ParallelFanoutThreshold;
        _parallelOptions = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) };
        _slowPublishWarningMs = Math.Max(0, 500);
    }

    public string Path { get; }
    public IReadOnlyList<MediaTrack> Tracks => _tracks;
    public int SubscriberCount => _subscribers.Count;
    public long PublishedPacketsCount => Interlocked.Read(ref _publishedPackets);
    public long SlowPublishCount => Interlocked.Read(ref _slowPublishes);
    internal event Action<MediaChannel>? Ready;
    internal event Action<MediaChannel>? Closed;

    internal void InitializeTracks(IReadOnlyList<MediaTrack> tracks)
    {
        if (_tracks.Length > 0)
            throw new InvalidOperationException($"Channel '{Path}' already has tracks initialized.");
        if (tracks == null || tracks.Count == 0)
            throw new ArgumentException("Producer must declare at least one track.", nameof(tracks));
        _tracks = tracks.ToArray();

        var maxStreamIndex = _tracks.Max(t => t.Index) + 1;
        _streamIndexToTrackIndex = new int[maxStreamIndex];
        Array.Fill(_streamIndexToTrackIndex, -1);
        for (int i = 0; i < _tracks.Length; i++)
            _streamIndexToTrackIndex[_tracks[i].Index] = i;

        _trackBytes = new long[_tracks.Length];
        _trackPackets = new long[_tracks.Length];
        _trackBitrateCalculators = new BitrateCalculator[_tracks.Length];
        for (int i = 0; i < _tracks.Length; i++)
            _trackBitrateCalculators[i] = new BitrateCalculator(
                _telemetryConfig.BitrateWindowSeconds,
                _telemetryConfig.BitrateMinSamples,
                _telemetryConfig.BitrateEwmaAlpha);

        _gopCache = new GopCache(tracks: _tracks.Select(t => (t.Index, t.MediaType)),
            maxGops: _options.CacheGops, maxPackets: _options.CacheMaxPackets, maxDurationMs: _options.CacheMaxDurationMs);
        _logger.LogInformation("Channel '{Path}' initialized with {Count} tracks: {Tracks}",
            Path, _tracks.Length, string.Join(", ", _tracks.Select(t => $"{t.Index}:{t.MediaType}/{t.CodecType}")));
        Ready?.Invoke(this);
    }

    public void Publish(PooledMediaPacket packet)
    {
        if (packet == null)
            throw new ArgumentNullException(nameof(packet));
        if (_disposed)
        { packet.ReleaseReference(); return; }
        Interlocked.Increment(ref _publishedPackets);
        packet.SequenceNumber = Interlocked.Increment(ref _sequence);
        var tracksSnapshot = _tracks;

        int trackIndex = -1;
        if (packet.StreamIndex < _streamIndexToTrackIndex.Length)
            trackIndex = _streamIndexToTrackIndex[packet.StreamIndex];

        if (trackIndex >= 0)
        {
            Interlocked.Add(ref _trackBytes[trackIndex], packet.DataLength);
            Interlocked.Increment(ref _trackPackets[trackIndex]);
            if (_telemetryConfig.Enabled)
                _trackBitrateCalculators[trackIndex].RecordPacket(packet.Timestamp.Ticks, packet.DataLength, packet.IsKeyPacket);

            try
            {
                tracksSnapshot[trackIndex].TryUpdateFromAccessUnit(packet.DataMemory, packet.IsKeyPacket);
            }
            catch (Exception ex) { _logger.LogWarning(ex, "Track {Idx} on '{Path}' failed to parse", packet.StreamIndex, Path); }
        }

        _gopCache?.Add(packet);
        var subs = GetSubscribersSnapshot();
        long startTs = _slowPublishWarningMs > 0 ? Stopwatch.GetTimestamp() : 0;
        if (subs.Length >= _parallelThreshold)
            Parallel.For(0, subs.Length, _parallelOptions, i => DeliverOne(subs[i], packet));
        else
            for (int i = 0; i < subs.Length; i++)
                DeliverOne(subs[i], packet);
        if (startTs != 0)
        {
            var elapsedMs = (Stopwatch.GetTimestamp() - startTs) * 1000.0 / Stopwatch.Frequency;
            if (elapsedMs >= _slowPublishWarningMs)
            {
                Interlocked.Increment(ref _slowPublishes);
                _logger.LogWarning("Slow Publish on '{Path}': {Elapsed:F1} ms for {SubCount} subs", Path, elapsedMs, subs.Length);
            }
        }
        packet.ReleaseReference();
    }

    private void DeliverOne(IMediaSubscriber sub, PooledMediaPacket packet)
    {
        if (!sub.SubscribedTrackIndices.Contains(packet.StreamIndex))
            return;
        packet.AddReference();
        try
        {
            sub.Deliver(packet);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Subscriber '{Id}' threw on '{Path}'", sub.SubscriberId, Path);
            packet.ReleaseReference();
        }
    }

    private IMediaSubscriber[] GetSubscribersSnapshot()
    {
        if (Interlocked.Exchange(ref _snapshotDirty, 0) == 1)
        {
            var values = _subscribers.Values;
            var arr = new IMediaSubscriber[values.Count];
            int i = 0;
            foreach (var v in values)
                arr[i++] = v;
            Volatile.Write(ref _subscribersSnapshot, arr);
            return arr;
        }
        return Volatile.Read(ref _subscribersSnapshot);
    }

    private void InvalidateSubscribersSnapshot() => Interlocked.Exchange(ref _snapshotDirty, 1);

    public void Subscribe(IMediaSubscriber subscriber)
    {
        ArgumentNullException.ThrowIfNull(subscriber);
        if (_disposed)
            throw new ObjectDisposedException(nameof(MediaChannel));
        if (!_subscribers.TryAdd(subscriber.SubscriberId, subscriber))
            throw new InvalidOperationException($"Subscriber '{subscriber.SubscriberId}' already subscribed.");
        InvalidateSubscribersSnapshot();
        _logger.LogDebug("Subscriber '{Id}' joined '{Path}' (total={Count})", subscriber.SubscriberId, Path, _subscribers.Count);
        var snapshot = _gopCache?.Snapshot() ?? Array.Empty<PooledMediaPacket>();
        try
        { subscriber.DeliverSnapshot(snapshot); }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Subscriber '{Id}' threw on snapshot for '{Path}'", subscriber.SubscriberId, Path);
            foreach (var p in snapshot)
                try
                {
                    p.ReleaseReference();
                }
                catch { }
        }
    }

    public void Unsubscribe(IMediaSubscriber subscriber)
    {
        if (subscriber == null)
            return;
        Unsubscribe(subscriber.SubscriberId);
    }

    public void Unsubscribe(string subscriberId)
    {
        if (_subscribers.TryRemove(subscriberId, out _))
        {
            InvalidateSubscribersSnapshot();
            _logger.LogDebug("Subscriber '{Id}' left '{Path}' (total={Count})", subscriberId, Path, _subscribers.Count);
        }
    }

    public MediaTrack? GetTrackByIndex(int index)
    {
        for (int i = 0; i < _tracks.Length; i++)
            if (_tracks[i].Index == index)
                return _tracks[i];
        return null;
    }

    public MediaTrack? GetTrackById(string trackId)
    {
        for (int i = 0; i < _tracks.Length; i++)
            if (string.Equals(_tracks[i].TrackId, trackId, StringComparison.OrdinalIgnoreCase))
                return _tracks[i];
        return null;
    }

    public IReadOnlyList<TrackMetrics> GetAllTrackMetrics()
    {
        var result = new TrackMetrics[_tracks.Length];
        for (int i = 0; i < _tracks.Length; i++)
        {
            result[i] = new TrackMetrics
            {
                TrackIndex = _tracks[i].Index,
                Codec = _tracks[i].SdpCodecName,
                MediaType = _tracks[i].MediaType,
                Bitrate = _trackBitrateCalculators[i].GetBitrate(),
                TotalBytes = Interlocked.Read(ref _trackBytes[i]),
                TotalPackets = Interlocked.Read(ref _trackPackets[i])
            };
        }
        return result;
    }

    public IEnumerable<IMediaSubscriber> GetSubscribers()
    {
        return _subscribers.Values;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        var snapshot = _subscribers.ToArray();
        _subscribers.Clear();
        foreach (var kv in snapshot)
            try
            {
                kv.Value.Dispose();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Subscriber dispose failed on '{Path}'", Path);
            }
        _gopCache?.Dispose();
        _gopCache = null;
        foreach (var calc in _trackBitrateCalculators)
            calc?.Clear();
        Closed?.Invoke(this);
        _tracks = Array.Empty<MediaTrack>();
    }
}

