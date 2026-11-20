using System;
using System.Threading;
using System.Threading.Tasks;

namespace NtStreamer.Client.Desktop.Playback;

internal interface IMediaPacketSource : IAsyncDisposable
{
    MediaSourceInfo? Info { get; }
    long Generation { get; }

    Task StartAsync(CancellationToken ct);
    Task StopAsync(CancellationToken ct);
    ValueTask<CompressedPacket?> ReadPacketAsync(CancellationToken ct);
}
