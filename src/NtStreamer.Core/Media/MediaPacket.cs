using System.Buffers;

namespace NtStreamer.Core.Media;

public ref struct MediaPacket
{
    private readonly Span<byte> mSpan;
    private readonly IMemoryOwner<byte>? mPooledMemory;

    public CodecType CodecType { get; set; }
    public bool IsKeyPacket { get; set; }
    public int StreamIndex { get; set; }
    public TimeSpan TimeSpan { get; set; }
    public MediaType MediaType => CodecType == CodecType.NONE ? MediaType.None : (int)CodecType > ushort.MaxValue ? MediaType.Audio : MediaType.Video;

    public Span<byte> Data => IsPooled ? mPooledMemory!.Memory.Span : mSpan;
    public bool IsPooled => mPooledMemory != null;

    private MediaPacket(IMemoryOwner<byte> memory, CodecType codecType)
    {
        mSpan = null;
        mPooledMemory = memory;
        CodecType = codecType;
    }

    public static MediaPacket CreatePooled(int size, CodecType pixelFormat)
    {
        var pool = MemoryPool<byte>.Shared;
        var memory = pool.Rent(size);
        return new MediaPacket(memory, pixelFormat);
    }
    
    public void CopyData(ReadOnlySpan<byte> data)
    {
        data.CopyTo(Data);
    }
}

