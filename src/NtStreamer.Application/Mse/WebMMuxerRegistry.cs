using Microsoft.Extensions.Logging;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Abstractions.Codecs;

namespace NtStreamer.Application.Mse;

/// <summary>
/// Ref-counted реестр WebM-муксеров по пути канала (аналог <see cref="Fmp4MuxerRegistry"/>):
/// муксинг канала выполняется один раз независимо от числа подключённых вкладок.
/// </summary>
public sealed class WebMMuxerRegistry
{
    private sealed class Entry
    {
        public required WebMMuxerSubscriber Muxer { get; init; }
        public int RefCount;
    }

    private readonly Dictionary<string, Entry> _muxers = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();
    private readonly ILoggerFactory _loggerFactory;
    private readonly IWebMMuxerEngineFactory _engineFactory;

    public WebMMuxerRegistry(ILoggerFactory loggerFactory, IWebMMuxerEngineFactory engineFactory)
    {
        _loggerFactory = loggerFactory;
        _engineFactory = engineFactory;
    }

    public WebMMuxerSubscriber Acquire(IMediaChannel channel)
    {
        lock (_gate)
        {
            if (_muxers.TryGetValue(channel.Path, out var existing))
            {
                existing.RefCount++;
                return existing.Muxer;
            }

            var logger = _loggerFactory.CreateLogger($"NtStreamer.Application.Mse.WebMMuxerSubscriber({channel.Path})");
            var muxer = new WebMMuxerSubscriber(channel, _engineFactory, logger: logger);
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

    public void Release(string path, WebMMuxerSubscriber muxer)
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

    private void RemoveEntry(string path, WebMMuxerSubscriber muxer)
    {
        lock (_gate)
        {
            if (_muxers.TryGetValue(path, out var entry) && ReferenceEquals(entry.Muxer, muxer))
                _muxers.Remove(path);
        }
    }
}
