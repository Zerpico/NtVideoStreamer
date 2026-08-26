using FFmpeg.AutoGen;
using NtStreamer.Codec.Transcoder.Utils;
using NtStreamer.Codec.Types;
using NtStreamer.Core.Models;
using System.Runtime.InteropServices;

namespace NtStreamer.Codec.Transcoder.Types;

/// <summary>
/// Managed wrapper around an <see cref="AVPacket"/> used inside the transcoding pipeline.
/// This is distinct from <see cref="Core.Models.PooledMediaPacket"/> which is the pipeline contract type.
/// </summary>
public sealed unsafe class FfMediaPacket : UnsafeWrapper<AVPacket>
{
    private readonly bool _isManualAllocateData;
    private readonly IntPtr? _controlDataPtr;

    private FfMediaPacket(AVPacket* packet, bool isManualAllocateData = false, IntPtr? controlDataPtr = null)
        : base(packet)
    {
        _isManualAllocateData = isManualAllocateData;
        _controlDataPtr = controlDataPtr;
    }

    /// <summary> Time base in which pts/dts/duration are expressed (encoder/stream time base). </summary>
    public AVRational? CodecTimeBase { get; set; }

    public AVMediaType MediaType { get; set; }

    public CodecType AudioCodecType { get; set; }

    public CodecType VideoCodecType { get; set; }

    public int SampleRate { get; set; }

    public bool IsFlush => Pointer != null && Pointer->data == null && Pointer->size == 0;

    public bool IsKeyPacket
    {
        get => !IsDisposed && (Pointer->flags & ffmpeg.AV_PKT_FLAG_KEY) > 0;
        set
        {
            if (IsDisposed)
                return;
            if (value)
                Pointer->flags |= ffmpeg.AV_PKT_FLAG_KEY;
        }
    }

    public int StreamIndex
    {
        get => IsDisposed ? -1 : Pointer->stream_index;
        set
        {
            if (!IsDisposed)
                Pointer->stream_index = value;
        }
    }

    public long Timestamp
    {
        get => IsDisposed ? 0 : Pointer->pts;
        set => Pointer->pts = value;
    }

    public long DecompressionTimestamp
    {
        get => IsDisposed ? 0 : Pointer->dts;
        set => Pointer->dts = value;
    }

    public long Duration
    {
        get => IsDisposed ? 0 : Pointer->duration;
        set => Pointer->duration = value;
    }

    /// <summary> Presentation timestamp expressed as a <see cref="TimeSpan"/>. </summary>
    public TimeSpan TimestampTs =>
        CodecTimeBase != null ? Timestamp.ToTimeSpanExact(CodecTimeBase.Value) : TimeSpan.FromTicks(Timestamp);

    public TimeSpan DurationTs =>
        CodecTimeBase != null ? Duration.ToTimeSpanExact(CodecTimeBase.Value) : TimeSpan.FromTicks(Duration);

    /// <summary> Read-only view over the packet payload. </summary>
    public ReadOnlySpan<byte> Data =>
        IsDisposed || Pointer->data == null ? ReadOnlySpan<byte>.Empty : new ReadOnlySpan<byte>(Pointer->data, Pointer->size);

    public static implicit operator AVPacket*(FfMediaPacket packet) => packet.Pointer;

    /// <summary> Creates a packet with a padded copy of <paramref name="data"/>. Returns null when there is nothing to copy. </summary>
    public static FfMediaPacket? Create(ReadOnlySpan<byte> data, TimeSpan timestamp)
    {
        if (data.Length <= 0)
            return null;

        var packet = AllocatePadded(data.Length, timestamp, out var dataPtr);

        fixed (byte* dataSrcPtr = &data[0])
            Buffer.MemoryCopy(dataSrcPtr, dataPtr.ToPointer(), data.Length, data.Length);

        return new FfMediaPacket(packet, true, dataPtr);
    }

    /// <summary>
    /// Allocates a buffer for the compressed data plus an <c>AV_INPUT_BUFFER_PADDING_SIZE</c> zeroed tail.
    /// The tail is mandatory: FFmpeg decoders read the bitstream in machine words and legitimately read past the
    /// declared size. Without it, that read is an out-of-bounds access.
    /// </summary>
    private static AVPacket* AllocatePadded(int size, TimeSpan timestamp, out IntPtr dataPtr)
    {
        var packet = ffmpeg.av_packet_alloc();
        dataPtr = Marshal.AllocHGlobal(size + ffmpeg.AV_INPUT_BUFFER_PADDING_SIZE);

        new Span<byte>((byte*)dataPtr + size, ffmpeg.AV_INPUT_BUFFER_PADDING_SIZE).Clear();

        packet->data = (byte*)dataPtr.ToPointer();
        packet->size = size;
        packet->pts = timestamp.Ticks;

        return packet;
    }

    /// <summary> Allocates a new empty packet (used to receive encoder output). </summary>
    public static FfMediaPacket AllocateEmpty() => new(ffmpeg.av_packet_alloc());

    /// <summary> Creates a flush (drain) packet. </summary>
    public static FfMediaPacket CreateFlushPacket(int streamIndex)
    {
        var packet = ffmpeg.av_packet_alloc();
        packet->stream_index = streamIndex;
        packet->data = null;
        packet->size = 0;
        return new FfMediaPacket(packet);
    }

    /// <summary> Rescales pts/dts/duration from the encoder time base to the stream time base. </summary>
    public void RescaleTimestamp(AVRational codecTimeBase, AVRational streamTimeBase) =>
        ffmpeg.av_packet_rescale_ts(Pointer, codecTimeBase, streamTimeBase);

    /// <summary> Unreferences the packet payload. </summary>
    public void Wipe() => ffmpeg.av_packet_unref(Pointer);

    protected override void OnDisposing()
    {
        if (_isManualAllocateData && _controlDataPtr != null)
            Marshal.FreeHGlobal(_controlDataPtr.Value);

        var ptr = Pointer;
        if (ptr == null)
            return;

        ffmpeg.av_packet_free(&ptr);
        UpdatePointer(ptr);
    }
}
