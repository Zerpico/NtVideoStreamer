using Microsoft.Extensions.Logging;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Abstractions.Codecs;

namespace NtStreamer.Application.Mse;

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
    private readonly IFmp4MuxerEngineFactory _engineFactory;

    public Fmp4MuxerRegistry(ILoggerFactory loggerFactory, IFmp4MuxerEngineFactory engineFactory)
    {
        _loggerFactory = loggerFactory;
        _engineFactory = engineFactory;
    }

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
            var muxer = new Fmp4MuxerSubscriber(channel, _engineFactory, logger: logger);
            var entry = new Entry { Muxer = muxer, RefCount = 1 };
            _muxers[channel.Path] = entry;

            muxer.Closed += () => RemoveEntry(channel.Path, muxer);

            try
            {
                channel.Subscribe(muxer);
            }
            catch
            {
                _muxers.Remove(channel.Path);
                muxer.Dispose();
                throw;
            }

            return muxer;
        }
    }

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
