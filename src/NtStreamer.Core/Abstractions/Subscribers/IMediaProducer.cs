using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NtStreamer.Core.Models;

namespace NtStreamer.Core.Abstractions;

public interface IMediaProducer : IAsyncDisposable
{
    string Path { get; }
    IReadOnlyList<MediaTrack> Tracks { get; }
    Task StartAsync(IPublishingChannel channel, CancellationToken cancellationToken);
    Task StopAsync(CancellationToken cancellationToken);
}
