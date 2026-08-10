using NtStreamer.Core.Models;

namespace NtStreamer.Core.Abstractions.Codecs;

public interface IDemuxerFile : IDisposable
{
    IReadOnlyList<MediaTrack> Tracks { get; }
    IAsyncEnumerable<PooledMediaPacket> ReadPacketsAsync(CancellationToken token);
}
