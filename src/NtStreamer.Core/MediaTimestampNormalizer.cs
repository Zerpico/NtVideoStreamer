using NtStreamer.Core.Models;

namespace NtStreamer.Core;

/// <summary>Single-producer timeline translation. Owns packets accepted by Push.</summary>
public sealed class MediaTimestampNormalizer : IDisposable
{
    private readonly HashSet<int> _waiting;
    private readonly Queue<PooledMediaPacket> _pending = new();
    private readonly int _maxPackets;
    private readonly long _maxBytes;
    private long _bytes;
    private TimeSpan? _origin;
    private bool _started;
    private bool _disposed;

    public MediaTimestampNormalizer(IEnumerable<int> mediaTracks, int maxPackets = 4096,
        long maxBytes = 32L * 1024 * 1024)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxPackets);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxBytes);
        _waiting = new HashSet<int>(mediaTracks);
        _maxPackets = maxPackets;
        _maxBytes = maxBytes;
    }

    public void Push(PooledMediaPacket packet)
    {
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (packet.AllocatedSize > _maxBytes - _bytes || _pending.Count >= _maxPackets)
                throw new InvalidOperationException("Producer timeline startup buffer exceeded its limit.");

            var dts = packet.DecodeTimestamp ?? packet.Timestamp;
            if (_started)
            {
                if (dts < _origin)
                    throw new InvalidOperationException("Packet precedes the established producer timeline origin.");
            }
            else
            {
                _origin = _origin is null || dts < _origin ? dts : _origin;
                _waiting.Remove(packet.StreamIndex);
                _started = _waiting.Count == 0;
            }

            _pending.Enqueue(packet);
            _bytes += packet.AllocatedSize;
        }
        catch
        {
            packet.ReleaseReference();
            throw;
        }
    }

    public bool TryRead(out PooledMediaPacket? packet)
    {
        packet = null;
        if (!_started || !_pending.TryDequeue(out packet))
            return false;

        _bytes -= packet.AllocatedSize;
        packet.Timestamp -= _origin!.Value;
        if (packet.DecodeTimestamp is { } dts)
            packet.DecodeTimestamp = dts - _origin.Value;

        return true;
    }

    /// <summary>Завершает вход. Неполный старт нельзя молча потерять при конце файла.</summary>
    public void Complete()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_started && _pending.Count != 0)
            throw new InvalidOperationException("Producer ended before all declared media tracks supplied a packet.");
    }

    public void Dispose()
    {
        _disposed = true;
        while (_pending.TryDequeue(out var packet))
        {
            packet.ReleaseReference();
        }
        _bytes = 0;
    }
}
