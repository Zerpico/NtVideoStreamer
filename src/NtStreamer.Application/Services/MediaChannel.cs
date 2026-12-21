using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NtStreamer.Application.Abstractions;
using NtStreamer.Core.Configuration;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Abstractions.Telemetry;
using NtStreamer.Core.Models;
using NtStreamer.Core.Models.Telemetry;

namespace NtStreamer.Application.Services;

internal sealed class MediaChannel : IProducerChannel, IDisposable
{
    private readonly ILogger _logger;
    private readonly object _lifecycleLock = new();
    private readonly ConcurrentDictionary<string, IMediaSubscriber> _subscribers = new();
    private readonly CommonConfig _options;
    private readonly IMetricsSink _metricsSink;
    private MediaTrack[] _tracks = Array.Empty<MediaTrack>();
    private int[] _streamIndexToTrackIndex = Array.Empty<int>();
    private MediaPacketJournal? _journal;
    private MediaPacketDispatcher[] _dispatchers = Array.Empty<MediaPacketDispatcher>();
    private int _nextDispatcher;
    private long _undeclaredTrackPackets;
    private volatile bool _disposed;
    private long _sequence;

    internal MediaChannel(string path, CommonConfig options, IMetricsSink metricsSink, ILogger? logger = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(metricsSink);
        Path = path;
        _options = options;
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.JournalMaxPackets);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.JournalMaxBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.CacheGops);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.CacheMaxDurationMs);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.DispatcherGroups);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.SubscriberMaxPackets);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.SubscriberMaxBytes);
        _metricsSink = metricsSink;
        _logger = logger ?? NullLogger.Instance;
    }

    public string Path { get; }
    internal ChannelStatusStore.Run? Run { get; init; }
    public void ReportStatus(ChannelStatus status)
    {
        lock (_lifecycleLock)
            if (!_disposed) Run?.Report(status);
    }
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

        // Карта streamIndex -> позиция в _tracks нужна для парсинга конфигурации трека
        // (TryUpdateFromAccessUnit) в горячем пути. Метрики её больше не используют -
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

        _journal = new MediaPacketJournal(_tracks.Select(t => (t.Index, t.RequiresKeyFrame)),
            capacity: _options.JournalMaxPackets, maxBytes: _options.JournalMaxBytes,
            maxGops: Math.Max(_options.CacheGops, MediaPacketJournal.MinimumSnapshotKeyFrameStarts),
            maxDurationMs: _options.CacheMaxDurationMs);

        _dispatchers = Enumerable.Range(0, _options.DispatcherGroups)
            .Select(_ => new MediaPacketDispatcher(_journal, _tracks.Select(t => t.Index), _logger, _metricsSink, Path))
            .ToArray();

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
        ArgumentNullException.ThrowIfNull(packet);
        try
        {
            lock (_lifecycleLock)
            {
                if (_disposed)
                    return;

                PublishCore(packet);
            }
        }
        finally
        {
            packet.ReleaseReference();
        }
    }

    private void PublishCore(PooledMediaPacket packet)
    {
        packet.SequenceNumber = ++_sequence;

        int trackIndex = -1;
        if ((uint)packet.StreamIndex < (uint)_streamIndexToTrackIndex.Length)
            trackIndex = _streamIndexToTrackIndex[packet.StreamIndex];

        // Пакет чужого трека - ошибка продьюсера, но не повод останавливать канал:
        // журнал такой пакет не примет, поэтому отбрасываем его здесь и пишем предупреждение.
        if (trackIndex < 0)
        {
            if (_tracks.Length != 0)
                WarnUndeclaredTrack(packet.StreamIndex);
            return;
        }

        try
        {
            _tracks[trackIndex].TryUpdateFromAccessUnit(packet.DataMemory, packet.IsKeyPacket);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Track {Idx} on '{Path}' failed to parse", packet.StreamIndex, Path);
        }

        // метрика отправки пакета подписчикам
        _metricsSink.Record(new ChannelPacketMetric
        {
            Channel = Path,
            TrackIndex = packet.StreamIndex,
            TimestampTicks = Stopwatch.GetTimestamp(),
            Bytes = packet.DataLength,
            IsKeyPacket = packet.IsKeyPacket
        });

        _journal?.Append(packet);
        if (Run?.Status.Phase is ChannelPhase.Starting or ChannelPhase.Reconnecting)
            Run.Report(ChannelStatus.Live);
    }

    private void WarnUndeclaredTrack(int streamIndex)
    {
        var count = Interlocked.Increment(ref _undeclaredTrackPackets);
        if (count > 3 && count % 1000 != 0)
            return;

        _logger.LogWarning(
            "Channel '{Path}': dropped packet of undeclared track {TrackIndex} (total {Count}); the producer publishes an index the channel did not declare",
            Path, streamIndex, count);
    }

    public void Subscribe(IMediaSubscriber subscriber)
    {
        ArgumentNullException.ThrowIfNull(subscriber);
        IMediaPacketReader reader;
        lock (_lifecycleLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_dispatchers.Length == 0)
                throw new InvalidOperationException("Channel tracks are not initialized.");

            reader = _dispatchers[(uint)_nextDispatcher++ % (uint)_dispatchers.Length]
                .Attach(
                    subscriber.SubscribedTrackIndices,
                    _options.SubscriberMaxPackets,
                    _options.SubscriberMaxBytes,
                    subscriber.StartupMode);
            if (!_subscribers.TryAdd(subscriber.SubscriberId, subscriber))
            {
                reader.Dispose();
                throw new InvalidOperationException($"Subscriber '{subscriber.SubscriberId}' already subscribed.");
            }
            _metricsSink.Record(new SubscriberMetric
            {
                Channel = Path,
                TimestampTicks = Stopwatch.GetTimestamp(),
                Change = SubscriberChange.Joined,
                Subscriber = subscriber
            });
        }
        _logger.LogDebug("Subscriber '{Id}' joined '{Path}' (total={Count})", subscriber.SubscriberId, Path, _subscribers.Count);
        try
        {
            subscriber.StartReading(reader);
        }
        catch
        {
            reader.Dispose();
            Unsubscribe(subscriber);
            throw;
        }
    }

    public void Unsubscribe(IMediaSubscriber subscriber)
    {
        if (subscriber == null)
            return;
        lock (_lifecycleLock)
        {
            if (((ICollection<KeyValuePair<string, IMediaSubscriber>>)_subscribers)
                .Remove(new KeyValuePair<string, IMediaSubscriber>(subscriber.SubscriberId, subscriber)))
            {
                RecordUnsubscribe(subscriber.SubscriberId);
            }
        }
    }

    public void Unsubscribe(string subscriberId)
    {
        lock (_lifecycleLock)
        {
            if (_subscribers.TryRemove(subscriberId, out _))
            {
                RecordUnsubscribe(subscriberId);
            }
        }
    }

    private void RecordUnsubscribe(string subscriberId)
    {
        _metricsSink.Record(new SubscriberMetric
        {
            Channel = Path,
            TimestampTicks = Stopwatch.GetTimestamp(),
            Change = SubscriberChange.Left,
            SubscriberId = subscriberId
        });
        _logger.LogDebug("Subscriber '{Id}' left '{Path}' (total={Count})", subscriberId, Path, _subscribers.Count);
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
        KeyValuePair<string, IMediaSubscriber>[] snapshot;
        MediaPacketJournal? journal;
        lock (_lifecycleLock)
        {
            if (_disposed)
                return;

            _disposed = true;
            snapshot = _subscribers.ToArray();
            _subscribers.Clear();
            journal = _journal;
            _journal = null;
        }

        foreach (var dispatcher in _dispatchers)
        {
            dispatcher.Dispose();
        }

        journal?.Dispose();
        foreach (var kv in snapshot)
            try
            {
                kv.Value.Dispose();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Subscriber dispose failed on '{Path}'", Path);
            }
        // Сигнал телеметрии очистить ячейки этого канала (TTL - подстраховка на случай дропа).
        if (_tracks.Length > 0)
            _metricsSink.Record(new ChannelClosedMetric { Channel = Path, TimestampTicks = Stopwatch.GetTimestamp() });
        Closed?.Invoke(this);
    }
}

