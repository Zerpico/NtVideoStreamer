using System.Threading.Channels;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Models;

namespace Mse.Tests.TestDoubles;

internal sealed class TestPacketReader : IMediaPacketReader, IDisposable
{
    private readonly Channel<PooledMediaPacket> _packets = Channel.CreateUnbounded<PooledMediaPacket>();

    public void Add(PooledMediaPacket packet) => _packets.Writer.TryWrite(packet);

    public MediaPacketReadResult TryRead(out PooledMediaPacket? packet)
        => _packets.Reader.TryRead(out packet) ? MediaPacketReadResult.Packet : MediaPacketReadResult.Empty;

    public long DroppedPackets => Dropped;

    /// <summary>Сколько "потерянных" пакетов сообщать подписчику в метриках.</summary>
    public long Dropped { get; set; }

    public async ValueTask WaitForDataAsync(CancellationToken cancellationToken = default)
        => await _packets.Reader.WaitToReadAsync(cancellationToken);

    public void Dispose()
    {
        _packets.Writer.TryComplete();
        while (_packets.Reader.TryRead(out var packet))
        {
            packet.ReleaseReference();
        }
    }
}
