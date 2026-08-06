using NtStreamer.Core.Models;

namespace NtStreamer.Core.Abstractions;

public interface IDemuxerFile : IDisposable
{
    IReadOnlyList<MediaTrack> Tracks { get; }
    IAsyncEnumerable<PooledMediaPacket> ReadPacketsAsync(CancellationToken token);
}