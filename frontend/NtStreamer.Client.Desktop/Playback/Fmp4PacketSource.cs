using System;
using System.Threading;
using System.Threading.Tasks;

namespace NtStreamer.Client.Desktop.Playback;

internal sealed class Fmp4PacketSource : IMediaPacketSource
{
    private readonly string _url;
    private Fmp4WebSocketStream? _stream;
    private Fmp4Demuxer? _demuxer;
    private bool _disposed;

    public Fmp4PacketSource(string url)
    {
        _url = url;
    }

    public MediaSourceInfo? Info { get; private set; }
    public long Generation => 1;

    public Task StartAsync(CancellationToken ct)
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(Fmp4PacketSource));
        }

        ct.ThrowIfCancellationRequested();
        FfmpegBootstrap.EnsureInitialized();

        _stream = new Fmp4WebSocketStream(_url);
        _stream.Connect();

        ct.ThrowIfCancellationRequested();

        _demuxer = new Fmp4Demuxer(_stream);
        _demuxer.Open();
        Info = _demuxer.Info;

        return Task.CompletedTask;
    }

    public ValueTask<CompressedPacket?> ReadPacketAsync(CancellationToken ct)
    {
        if (_disposed || _demuxer is null)
        {
            return ValueTask.FromResult<CompressedPacket?>(null);
        }

        ct.ThrowIfCancellationRequested();
        return ValueTask.FromResult(_demuxer.ReadPacket());
    }

    public void Abort()
    {
        _stream?.Dispose();
    }

    /// <summary>
    /// Прекращает чтение, но не освобождает демуксер/поток - это делает
    /// <see cref="Dispose"/> / <see cref="DisposeAsync"/>.
    /// </summary>
    public Task StopAsync(CancellationToken ct)
    {
        Abort();
        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        Dispose();
        return ValueTask.CompletedTask;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Info = null;

        _demuxer?.Dispose();
        _demuxer = null;

        _stream?.Dispose();
        _stream = null;
    }
}
