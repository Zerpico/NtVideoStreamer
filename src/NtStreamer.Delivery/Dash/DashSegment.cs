using Mp4BoxKit;
using NtStreamer.Core.Buffers;

namespace NtStreamer.Delivery.Dash;

/// <summary>
/// DASH segment with refcount: one shared buffer is used by the packager window and
/// in-flight HTTP responses. Callers retain a reference before use and Release afterwards.
/// </summary>
public sealed class DashSegment
{
    private readonly MediaBufferLease _lease;

    public Fmp4SegmentKind Kind { get; }
    public uint Number { get; }
    public long EarliestPresentationTime { get; }
    public long Duration { get; }
    public uint TimeScale { get; }
    public bool StartsWithKeyFrame { get; }
    public int SampleCount { get; }
    public long Offset { get; }
    public int Length { get; }
    public ReadOnlyMemory<byte> Data => _lease.Data;

    internal DashSegment(Fmp4Segment segment, Action? onReleased = null)
    {
        ArgumentNullException.ThrowIfNull(segment);
        _lease = MediaBufferLease.Create(segment.Data, segment, onReleased);
        Kind = segment.Kind;
        Number = segment.SequenceNumber;
        EarliestPresentationTime = segment.EarliestPresentationTime;
        Duration = segment.Duration;
        TimeScale = segment.TimeScale;
        StartsWithKeyFrame = segment.StartsWithKeyFrame;
        SampleCount = segment.SampleCount;
        Offset = segment.Offset;
        Length = segment.Data.Length;
    }

    public bool TryAddRef() => _lease.TryAddRef();

    public void Release() => _lease.Release();
}
