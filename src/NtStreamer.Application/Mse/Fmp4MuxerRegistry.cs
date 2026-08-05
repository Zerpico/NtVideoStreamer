using Microsoft.Extensions.Logging;
using NtStreamer.Core.Abstractions;

namespace NtStreamer.Application.Mse;

/// <summary>
/// Ref-counted registry of one <see cref="Fmp4MuxerSubscriber"/> per channel path. The first
/// <see cref="MseWebSocketClient"/> to attach to a path creates the muxer and subscribes it to
/// the channel; the last one to detach tears it down. Metrics are not this class's business —
/// the muxer itself reports its browser clients via <see cref="ISubscriberGroup"/>.
/// </summary>
public sealed class Fmp4MuxerRegistry
{
    private sealed class Entry
    {
        public required Fmp4MuxerSubscriber Muxer { get; init; }
        public int RefCount;
    }

    private readonly Dictionary<string, Entry> _muxers = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();
    private readonly ILoggerFactory _loggerFactory;

    public Fmp4MuxerRegistry(ILoggerFactory loggerFactory)
    {
        _loggerFactory = loggerFactory;
    }

    /// <summary>Get or create the muxer for a channel path and increment its ref count.</summary>
    public Fmp4MuxerSubscriber Acquire(IMediaChannel channel)
    {
        lock (_gate)
        {
            if (_muxers.TryGetValue(channel.Path, out var existing))
            {
                existing.RefCount++;
                return existing.Muxer;
            }

            var logger = _loggerFactory.CreateLogger($"NtStreamer.Application.Mse.Fmp4MuxerSubscriber({channel.Path})");
            var muxer = new Fmp4MuxerSubscriber(channel, logger: logger);
            var entry = new Entry { Muxer = muxer, RefCount = 1 };
            _muxers[channel.Path] = entry;

            // Fires when the muxer's worker stops, whether because the last client released it
            // (below) or because the underlying channel closed independently (MediaChannel.Dispose
            // disposes every subscriber directly) — either way the stale entry must go.
            muxer.Closed += () => RemoveEntry(channel.Path, muxer);

            try
            {
                channel.Subscribe(muxer);
            }
            catch
            {
                // Канал успели выключить между ожиданием продьюсера и подпиской —
                // запись в реестре останется мёртвой, если её не убрать прямо здесь.
                _muxers.Remove(channel.Path);
                muxer.Dispose();
                throw;
            }

            return muxer;
        }
    }

    /// <summary>Decrement the ref count for a path; disposes the muxer once it hits zero.</summary>
    public void Release(string path, Fmp4MuxerSubscriber muxer)
    {
        bool shouldDispose;
        lock (_gate)
        {
            if (!_muxers.TryGetValue(path, out var entry) || !ReferenceEquals(entry.Muxer, muxer))
                return;

            entry.RefCount--;
            shouldDispose = entry.RefCount <= 0;
            if (shouldDispose)
                _muxers.Remove(path);
        }

        if (shouldDispose)
            muxer.Dispose();
    }

    private void RemoveEntry(string path, Fmp4MuxerSubscriber muxer)
    {
        lock (_gate)
        {
            if (_muxers.TryGetValue(path, out var entry) && ReferenceEquals(entry.Muxer, muxer))
                _muxers.Remove(path);
        }
    }
}
