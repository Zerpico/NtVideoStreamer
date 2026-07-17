using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Models;

namespace NtStreamer.Application.Services;

public sealed class PushMediaProducer : IMediaProducer
{
    private IPublishingChannel? _channel;
    private volatile bool _disposed;

    public PushMediaProducer(string path, IReadOnlyList<MediaTrack> tracks)
    {
        Path = path ?? throw new ArgumentNullException(nameof(path));
        Tracks = tracks ?? throw new ArgumentNullException(nameof(tracks));
        if (tracks.Count == 0) throw new ArgumentException("At least one track is required.", nameof(tracks));
    }

    public string Path { get; init; }
    public IReadOnlyList<MediaTrack> Tracks { get; }
    public IPublishingChannel? Channel => _channel;

    Task IMediaProducer.StartAsync(IPublishingChannel channel, CancellationToken ct) { _channel = channel; return Task.CompletedTask; }
    Task IMediaProducer.StopAsync(CancellationToken ct) { _channel = null; return Task.CompletedTask; }

    public void Publish(PooledMediaPacket packet)
    {
        if (packet == null) throw new ArgumentNullException(nameof(packet));
        var ch = _channel;
        if (_disposed || ch == null) { packet.ReleaseReference(); return; }
        ch.Publish(packet);
    }

    public ValueTask DisposeAsync() { _disposed = true; _channel = null; return ValueTask.CompletedTask; }
}

