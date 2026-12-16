namespace NtStreamer.Delivery.Common.Buffers;

/// <summary>Shared accounting for buffered media segments across delivery protocols.</summary>
public sealed class SegmentMemoryBudget
{
    private long _reservedBytes;

    public SegmentMemoryBudget(long limitBytes)
    {
        if (limitBytes <= 0)
            throw new ArgumentOutOfRangeException(nameof(limitBytes));
        LimitBytes = limitBytes;
    }

    public long LimitBytes { get; }
    public long ReservedBytes => Interlocked.Read(ref _reservedBytes);

    public bool TryReserve(long bytes)
    {
        if (bytes <= 0)
            return true;
        while (true)
        {
            var current = Interlocked.Read(ref _reservedBytes);
            if (bytes > LimitBytes - current)
                return false;
            if (Interlocked.CompareExchange(ref _reservedBytes, current + bytes, current) == current)
                return true;
        }
    }

    public void Release(long bytes)
    {
        if (bytes <= 0)
            return;
        while (true)
        {
            var current = Interlocked.Read(ref _reservedBytes);
            var next = Math.Max(0, current - bytes);
            if (Interlocked.CompareExchange(ref _reservedBytes, next, current) == current)
                return;
        }
    }
}
