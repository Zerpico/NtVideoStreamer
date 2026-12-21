using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Abstractions.Telemetry;
using NtStreamer.Core.Configuration;
using NtStreamer.Delivery.Common.Buffers;
using NtStreamer.Delivery.Common.Selection;

namespace NtStreamer.Delivery.Hls;

/// <summary>
/// Реестр live-HLS упаковщиков: один на канал, запуск по требованию, глобальный
/// лимит буферов и очистка простаивающих потоков.
/// </summary>
public sealed class HlsStreamRegistry : IDisposable
{
    private sealed class Entry(IMediaChannel channel, HlsStreamPackager packager)
    {
        public IMediaChannel Channel { get; } = channel;
        public HlsStreamPackager Packager { get; } = packager;
    }

    private readonly object _gate = new();
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly MuxerConfig _config;
    private readonly ILoggerFactory _loggerFactory;
    private readonly IMetricsSink? _metricsSink;
    private readonly SegmentMemoryBudget _budget;
    private bool _disposed;

    public HlsStreamRegistry(
        IOptions<MuxerConfig> options,
        ILoggerFactory loggerFactory,
        IMetricsSink? metricsSink = null,
        SegmentMemoryBudget? budget = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        _loggerFactory = loggerFactory ?? throw new ArgumentNullException(nameof(loggerFactory));
        _metricsSink = metricsSink;
        _config = CopyNormalized(options.Value);
        _budget = budget ?? new SegmentMemoryBudget(_config.MaxTotalSegmentBytes);
    }

    public int ActiveStreams
    {
        get { lock (_gate) return _entries.Count; }
    }

    public long ReservedBytes => _budget.ReservedBytes;

    public HlsStreamPackager? Acquire(IMediaChannel channel)
    {
        ArgumentNullException.ThrowIfNull(channel);
        CleanupIdle(DateTimeOffset.UtcNow);

        HlsStreamPackager? stale = null;
        var canCreate = false;
        lock (_gate)
        {
            if (_disposed)
                return null;
            if (_entries.TryGetValue(channel.Path, out var existing))
            {
                if (ReferenceEquals(existing.Channel, channel) && !existing.Packager.IsClosed)
                {
                    existing.Packager.Touch();
                    return existing.Packager;
                }
                _entries.Remove(channel.Path);
                if (!existing.Packager.IsClosed)
                    stale = existing.Packager;
            }

            canCreate = _entries.Count < _config.MaxActiveStreams;
        }

        stale?.Dispose();
        if (!canCreate)
            return null;

        var tracks = Fmp4TrackSelection.Select(channel);
        if (tracks.Count == 0)
            return null;

        var logger = _loggerFactory.CreateLogger<HlsStreamPackager>();
        var packager = new HlsStreamPackager(
            channel, tracks, _config, this, logger, _metricsSink);
        HlsStreamPackager? raced = null;
        HlsStreamPackager? existingPackager = null;
        lock (_gate)
        {
            if (_disposed)
            {
                raced = packager;
            }
            else if (_entries.TryGetValue(channel.Path, out var existing) &&
                !existing.Packager.IsClosed &&
                ReferenceEquals(existing.Channel, channel))
            {
                existing.Packager.Touch();
                existingPackager = existing.Packager;
                raced = packager;
            }
            else if (_entries.Count >= _config.MaxActiveStreams)
            {
                raced = packager;
            }
            else
            {
                _entries[channel.Path] = new Entry(channel, packager);
            }
        }

        if (raced is not null)
        {
            raced.Dispose();
            return existingPackager;
        }

        packager.Closed += () => Remove(packager);
        try
        {
            channel.Subscribe(packager);
        }
        catch
        {
            Remove(packager);
            packager.Dispose();
            return null;
        }

        return packager;
    }

    public bool TryReserve(int bytes) => _budget.TryReserve(bytes);

    public void Release(int bytes) => _budget.Release(bytes);

    public void CleanupIdle(DateTimeOffset now)
    {
        List<HlsStreamPackager>? expired = null;
        List<HlsStreamPackager>? active = null;
        var timeout = TimeSpan.FromSeconds(_config.IdleTimeoutSeconds);
        lock (_gate)
        {
            foreach (var pair in _entries.ToArray())
            {
                if (now - pair.Value.Packager.LastAccessUtc < timeout)
                {
                    (active ??= new()).Add(pair.Value.Packager);
                    continue;
                }
                _entries.Remove(pair.Key);
                (expired ??= new()).Add(pair.Value.Packager);
            }
        }

        if (expired is not null)
            foreach (var packager in expired)
                packager.Dispose();
        if (active is not null)
            foreach (var packager in active)
                packager.CleanupClients(now);
    }

    private void Remove(HlsStreamPackager packager)
    {
        lock (_gate)
        {
            if (_entries.TryGetValue(packager.ChannelPath, out var entry) &&
                ReferenceEquals(entry.Packager, packager))
            {
                _entries.Remove(packager.ChannelPath);
            }
        }
    }

    private static MuxerConfig CopyNormalized(MuxerConfig source)
    {
        var copy = new MuxerConfig
        {
            Fmp4FragmentMs = source.Fmp4FragmentMs,
            WebmClusterMs = source.WebmClusterMs,
            SegmentDurationMs = source.SegmentDurationMs,
            WindowSegments = source.WindowSegments,
            IdleTimeoutSeconds = source.IdleTimeoutSeconds,
            MaxTotalSegmentBytes = source.MaxTotalSegmentBytes,
            MaxActiveStreams = source.MaxActiveStreams
        };
        copy.NormalizeLegacyValues();
        return copy;
    }

    public void Dispose()
    {
        Entry[] entries;
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            entries = _entries.Values.ToArray();
            _entries.Clear();
        }

        foreach (var entry in entries)
            entry.Packager.Dispose();
    }
}
