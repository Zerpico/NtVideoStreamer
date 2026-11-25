using NtStreamer.Core.Models;

namespace NtStreamer.Core.Abstractions;

/// <summary>
/// Single-consumer view of a bounded media history and its live continuation.
/// The caller owns and must release each successfully read packet reference.
/// </summary>
public interface IMediaPacketReader : IDisposable
{
    MediaPacketReadResult TryRead(out PooledMediaPacket? packet);

    /// <summary>
    /// Пакеты, потерянные этим читателем из-за отставания (Overrun). Не включает пакеты,
    /// пропущенные по контракту: невыбранные треки и видео до точки входа.
    /// </summary>
    long DroppedPackets { get; }

    /// <summary>
    /// Waits for a possible state change after an Empty read. A wakeup does not
    /// guarantee a selected packet; call TryRead again to inspect the state.
    /// </summary>
    ValueTask WaitForDataAsync(CancellationToken cancellationToken = default);
}

public enum MediaPacketReadResult
{
    Packet,
    Empty,
    Overrun,
    Closed
}
