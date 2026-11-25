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
    private bool _startedIncomplete;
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

    /// <summary>Объявленные треки, которые ещё не прислали ни одного пакета.</summary>
    public IReadOnlyCollection<int> MissingTracks =>
        _waiting.Count == 0 ? Array.Empty<int>() : [.. _waiting];

    /// <summary>Старт произошёл, не дождавшись всех объявленных треков (лимит буфера).</summary>
    public bool StartedIncomplete => _startedIncomplete;

    /// <summary>
    /// Принимает пакет и забирает ссылку при успехе. Переполнение стартового буфера не бросает:
    /// таймлайн стартует с тем, что уже есть, чтобы канал не молчал из-за одного трека.
    /// Пакет, предшествующий установленному origin, отбрасывается (false) и освобождается.
    /// </summary>
    public bool Push(PooledMediaPacket packet)
    {
        ArgumentNullException.ThrowIfNull(packet);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            var dts = packet.DecodeTimestamp ?? packet.Timestamp;
            if (_started)
            {
                if (dts < _origin)
                {
                    packet.ReleaseReference();
                    return false;
                }
            }
            else
            {
                _origin = _origin is null || dts < _origin ? dts : _origin;
                _waiting.Remove(packet.StreamIndex);
                if (_waiting.Count == 0)
                {
                    _started = true;
                }
                else if (packet.AllocatedSize > _maxBytes - _bytes || _pending.Count >= _maxPackets)
                {
                    // Ждать молчащий трек бессрочно нельзя: лимит буфера важнее полноты набора.
                    _started = true;
                    _startedIncomplete = true;
                }
            }

            _pending.Enqueue(packet);
            _bytes += packet.AllocatedSize;
            return true;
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

    /// <summary>
    /// Завершает вход. Если таймлайн не стартовал, стартует принудительно: отдать накопленное
    /// честнее, чем молчать. Возвращает треки, которые так и не прислали пакетов.
    /// </summary>
    public IReadOnlyCollection<int> Complete()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_started)
        {
            _started = true;
            _startedIncomplete = _pending.Count != 0;
        }

        return _waiting.Count == 0 ? Array.Empty<int>() : [.. _waiting];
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
