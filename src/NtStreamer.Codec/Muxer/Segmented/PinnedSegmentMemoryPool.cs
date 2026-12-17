using System.Buffers;
using NtStreamer.Core;

namespace NtStreamer.Codec.Muxer.Segmented;

/// <summary>Адаптер пула pinned-памяти NtStreamer для Mp4BoxKit.</summary>
internal sealed class PinnedSegmentMemoryPool : MemoryPool<byte>
{
    public static PinnedSegmentMemoryPool Instance { get; } = new();

    public override int MaxBufferSize => int.MaxValue;

    public override IMemoryOwner<byte> Rent(int minBufferSize = -1)
    {
        if (minBufferSize == 0 || minBufferSize < -1)
            throw new ArgumentOutOfRangeException(nameof(minBufferSize));
        return PinnedMemoryPool<byte>.Shared.Rent(minBufferSize < 0 ? 1 : minBufferSize);
    }

    protected override void Dispose(bool disposing)
    {
    }
}
