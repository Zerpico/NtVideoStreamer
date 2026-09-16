using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NtStreamer.Application.Abstractions;
using NtStreamer.Core.Configuration;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Abstractions.Telemetry;
using NtStreamer.Core.Models;

namespace NtStreamer.Application.Services;

internal sealed class MediaChannel : IProducerChannel, IDisposable
{
    private readonly ILogger _logger;
    private readonly ConcurrentDictionary<string, IMediaSubscriber> _subscribers = new();
    private readonly CommonConfig _options;
    private readonly IMetricsSink _metricsSink;
    private MediaTrack[] _tracks = Array.Empty<MediaTrack>();
    private int[] _streamIndexToTrackIndex = Array.Empty<int>();
    private GopCache? _gopCache;
    private IMediaSubscriber[] _subscribersSnapshot = Array.Empty<IMediaSubscriber>();
    private int _snapshotDirty;
    private readonly int _slowPublishWarningMs;
    private volatile bool _disposed;
    private long _sequence;

    internal MediaChannel(string path, CommonConfig options, IMetricsSink metricsSink, ILogger? logger = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(metricsSink);
        Path = path;
        _options = options;
        _metricsSink = metricsSink;
        _logger = logger ?? NullLogger.Instance;
        _slowPublishWarningMs = Math.Max(0, 500);
    }

    public string Path { get; }
    public IReadOnlyList<MediaTrack> Tracks => _tracks;
    public int SubscriberCount => _subscribers.Count;
    internal event Action<MediaChannel>? Ready;
    internal event Action<MediaChannel>? Closed;

    public void InitializeTracks(IReadOnlyList<MediaTrack> tracks)
    {
        if (_tracks.Length > 0)
            throw new InvalidOperationException($"Channel '{Path}' already has tracks initialized.");
        if (tracks == null || tracks.Count == 0)
            throw new ArgumentException("Producer must declare at least one track.", nameof(tracks));
        _tracks = tracks.ToArray();

        // Карта streamIndex → позиция в _tracks нужна для парсинга конфигурации трека
        // (TryUpdateFromAccessUnit) в горячем пути. Метрики её больше не используют —
        // их накопитель ведёт собственный маппинг.
        var maxStreamIndex = _tracks.Max(t => t.Index) + 1;
        _streamIndexToTrackIndex = new int[maxStreamIndex];
        Array.Fill(_streamIndexToTrackIndex, -1);
        for (int i = 0; i < _tracks.Length; i++)
            _streamIndexToTrackIndex[_tracks[i].Index] = i;

        // Разовое объявление состава треков телеметрии: кодек/тип нельзя вывести из потока
        // пакетов, поэтому сообщаем их отдельным событием (не регистрация с жизненным циклом).
        _metricsSink.Record(new ChannelTracksMetric
        {
            Channel = Path,
            TimestampTicks = Stopwatch.GetTimestamp(),
            Tracks = _tracks.Select(BuildTrackInfo).ToArray()
        });

        _gopCache = new GopCache(tracks: _tracks.Select(t => (t.Index, t.MediaType)),
            maxGops: _options.CacheGops, maxPackets: _options.CacheMaxPackets, maxDurationMs: _options.CacheMaxDurationMs);

        _logger.LogInformation("Channel '{Path}' initialized with {Count} tracks: {Tracks}",
            Path, _tracks.Length, string.Join(", ", _tracks.Select(t => $"{t.Index}:{t.MediaType}/{t.CodecType}")));
        Ready?.Invoke(this);
    }

    private static ChannelTrackInfo BuildTrackInfo(MediaTrack t)
    {
        var info = new ChannelTrackInfo
        {
            TrackIndex = t.Index,
            MediaType = t.MediaType,
            CodecType = t.CodecType
        };
        return t switch
        {
            VideoTrack v => info with { Width = v.Width, Height = v.Height, FrameRate = v.FrameRate },
            AudioTrack a => info with { SampleRate = a.SampleRate, Channels = a.Channels },
            _ => info
        };
    }

    public void Publish(PooledMediaPacket packet)
    {
        if (packet == null)
            throw new ArgumentNullException(nameof(packet));
        if (_disposed)
        { packet.ReleaseReference(); return; }
        packet.SequenceNumber = ++_sequence;
        var tracksSnapshot = _tracks;

        // Метрики уходят в приёмник телеметрии (push): канал их не хранит и не считает —
        // только эмитит факт доставки пакета, остальное делает фоновый агрегатор.
        _metricsSink.Record(new ChannelPacketMetric
        {
            Channel = Path,
            TrackIndex = packet.StreamIndex,
            TimestampTicks = Stopwatch.GetTimestamp(),
            Bytes = packet.DataLength,
            IsKeyPacket = packet.IsKeyPacket
        });

        int trackIndex = -1;
        if (packet.StreamIndex < _streamIndexToTrackIndex.Length)
            trackIndex = _streamIndexToTrackIndex[packet.StreamIndex];

        if (trackIndex >= 0)
        {
            try
            {
                tracksSnapshot[trackIndex].TryUpdateFromAccessUnit(packet.DataMemory, packet.IsKeyPacket);
            }
            catch (Exception ex) { _logger.LogWarning(ex, "Track {Idx} on '{Path}' failed to parse", packet.StreamIndex, Path); }
        }

        var subs = GetSubscribersSnapshot();
        long startTs = (_slowPublishWarningMs > 0 && subs.Length > 0) ? Stopwatch.GetTimestamp() : 0;
        for (int i = 0; i < subs.Length; i++)
            DeliverOne(subs[i], packet);
        if (startTs != 0)
        {
            var elapsedMs = (Stopwatch.GetTimestamp() - startTs) * 1000.0 / Stopwatch.Frequency;
            if (elapsedMs >= _slowPublishWarningMs)
                _logger.LogWarning("Slow Publish on '{Path}': {Elapsed:F1} ms for {SubCount} subs", Path, elapsedMs, subs.Length);
        }
        _gopCache?.Add(packet);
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
            Interlocked.Exchange(ref _subscribersSnapshot, arr);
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
        _metricsSink.Record(new SubscriberMetric
        {
            Channel = Path,
            TimestampTicks = Stopwatch.GetTimestamp(),
            Change = SubscriberChange.Joined,
            Subscriber = subscriber
        });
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
            _metricsSink.Record(new SubscriberMetric
            {
                Channel = Path,
                TimestampTicks = Stopwatch.GetTimestamp(),
                Change = SubscriberChange.Left,
                SubscriberId = subscriberId
            });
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
        // Сигнал телеметрии очистить ячейки этого канала (TTL — подстраховка на случай дропа).
        if (_tracks.Length > 0)
            _metricsSink.Record(new ChannelClosedMetric { Channel = Path, TimestampTicks = Stopwatch.GetTimestamp() });
        Closed?.Invoke(this);
        _tracks = Array.Empty<MediaTrack>();
    }
}

