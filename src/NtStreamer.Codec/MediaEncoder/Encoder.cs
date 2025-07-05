using FFmpeg.AutoGen;
using NtStreamer.Codec.Common;
using NtStreamer.Codec.Helpers;

namespace NtStreamer.Codec.MediaEncoder;

public unsafe class Encoder : IDisposable
{
    private bool isDisposed;
    private readonly MediaPacket mPacket;
    private readonly AVCodecContext* mCodecContext;
    private readonly int _streamIndex;

    /// <summary> Initializes a new instance of Encoder </summary>
    /// <param name="codec">Codec context.</param>
    public Encoder(AVCodecContext* codec, int streamIndex = 0)
    {
        mCodecContext = codec;
        mPacket = MediaPacket.AllocateEmpty();
        _streamIndex = streamIndex;
    }

    ~Encoder() => Disposing(false);

    public void Dispose() => Disposing(true);

    private void Disposing(bool dispose)
    {
        if (isDisposed)
            return;

        OnDisposing();

        isDisposed = true;

        if (dispose)
            GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Writes the specified frame to this stream.
    /// </summary>
    /// <param name="frame">The media frame.</param>
    public void Push(Common.MediaFrame frame)
    {
        ffmpeg.avcodec_send_frame(mCodecContext, frame.Pointer)
            .ThrowIfError("Cannot send a frame to the encoder.");

        if (ffmpeg.avcodec_receive_packet(mCodecContext, mPacket) == 0)
        {
            //File.WriteAllBytes("1.h264", new ReadOnlySpan<byte>(mPacket.Pointer->data, mPacket.Pointer->size));
        }

        mPacket.Wipe();
    }

    /// <inheritdoc/>
    protected void OnDisposing()
    {
        FlushEncoder();
        mPacket.Dispose();

        fixed (AVCodecContext** codecContextRef = &mCodecContext)
        {
            ffmpeg.avcodec_free_context(codecContextRef);
        }
    }

    private void FlushEncoder()
    {
        ffmpeg.avcodec_flush_buffers(mCodecContext);
    }
}

