using Microsoft.Extensions.Logging;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Abstractions.Codecs;
using NtStreamer.Core.Models;

namespace NtStreamer.Application.Mse;

/// <summary>
/// Ref-counted реестр MSE-муксеров по тройке (путь канала, контейнер, набор треков):
/// муксинг выполняется один раз на уникальный запрос независимо от числа подключённых
/// клиентов, а клиенты с одинаковым (нормализованным) набором делят один экземпляр.
/// </summary>
public sealed class MseMuxerRegistry
{
    private sealed class Entry
    {
        public required MseMuxerSubscriber Muxer { get; init; }
        public int RefCount;
    }

    private readonly Dictionary<string, Entry> _muxers = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();
    private readonly ILoggerFactory _loggerFactory;

    public MseMuxerRegistry(ILoggerFactory loggerFactory) => _loggerFactory = loggerFactory;

    private static string KeyOf(string path, StreamContainer? container, string selectionKey) =>
        $"{container}|{selectionKey}|{path}";

    public MseMuxerSubscriber Acquire(
        IMediaChannel channel,
        IMseMuxerFactory factory,
        IReadOnlyList<int> trackIndices)
    {
        var selectionKey = TrackSelection.FromIndices(trackIndices).Key;
        var key = KeyOf(channel.Path, factory.Container, selectionKey);

        lock (_gate)
        {
            if (_muxers.TryGetValue(key, out var existing))
            {
                existing.RefCount++;
                return existing.Muxer;
            }

            var logger = _loggerFactory.CreateLogger(
                $"NtStreamer.Application.Mse.MseMuxerSubscriber({factory.Container}:{channel.Path}:{selectionKey})");
            var muxer = new MseMuxerSubscriber(channel, factory, trackIndices, logger: logger);
            _muxers[key] = new Entry { Muxer = muxer, RefCount = 1 };

            muxer.Closed += () => RemoveEntry(key, muxer);

            try
            {
                channel.Subscribe(muxer);
            }
            catch
            {
                _muxers.Remove(key);
                muxer.Dispose();
                throw;
            }

            return muxer;
        }
    }

    public void Release(string path, MseMuxerSubscriber muxer)
    {
        var key = KeyOf(path, muxer.Container, muxer.SelectionKey);

        bool shouldDispose;
        lock (_gate)
        {
            if (!_muxers.TryGetValue(key, out var entry) || !ReferenceEquals(entry.Muxer, muxer))
                return;

            entry.RefCount--;
            shouldDispose = entry.RefCount <= 0;
            if (shouldDispose)
                _muxers.Remove(key);
        }

        if (shouldDispose)
            muxer.Dispose();
    }

    private void RemoveEntry(string key, MseMuxerSubscriber muxer)
    {
        lock (_gate)
        {
            if (_muxers.TryGetValue(key, out var entry) && ReferenceEquals(entry.Muxer, muxer))
                _muxers.Remove(key);
        }
    }
}
