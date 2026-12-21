using Mp4BoxKit;
using NtStreamer.Core.Buffers;

namespace NtStreamer.Delivery.Hls;

/// <summary>
/// HLS-сегмент с refcount поверх общего <see cref="MediaBufferLease"/>.
/// </summary>
public sealed class HlsSegment
{
    private readonly MediaBufferLease _lease;

    public Fmp4SegmentKind Kind { get; }
    public long Number { get; }
    public double DurationSeconds { get; }
    public int Length { get; }
    public ReadOnlyMemory<byte> Data => _lease.Data;

    internal HlsSegment(
        Fmp4Segment segment,
        long number,
        double durationSeconds,
        Action? onReleased = null)
    {
        ArgumentNullException.ThrowIfNull(segment);
        _lease = MediaBufferLease.Create(segment.Data, segment, onReleased);
        Kind = segment.Kind;
        Number = number;
        DurationSeconds = durationSeconds;
        Length = segment.Data.Length;
    }

    public bool TryAddRef() => _lease.TryAddRef();

    public void Release() => _lease.Release();
}
