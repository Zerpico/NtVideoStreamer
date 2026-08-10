using FFmpeg.AutoGen;
using NtStreamer.Core.Abstractions.Codecs;
using NtStreamer.Core.Models;
using static FFmpeg.AutoGen.ffmpeg;

namespace NtStreamer.Codec.Encoder;

/// <summary>
/// Универсальный медиа-энкодер поверх FFmpeg. Владеет codec context, кадром и пакетом.
/// Сам не ведёт таймингов (fps-пейсинг — ответственность продьюсера).
/// </summary>
public unsafe class MediaEncoder : IDisposable, IMediaEncoder
{
    public EncoderConfig EncoderConfig { get; }
    public CodecType CodecType => _codecType;
    private AVCodecContext* _codecContext;
    private readonly CodecType _codecType;
    private readonly int _width;
    private readonly int _height;
    private AVFrame* _frame;
    private AVPacket* _packet;
    private bool _disposedValue;

    public MediaEncoder(AVCodecContext* codecContext, EncoderConfig encoderConfig, CodecType codecType)
    {
        EncoderConfig = encoderConfig;
        _codecContext = codecContext;
        _codecType = codecType;
        _width = codecContext->width;
        _height = codecContext->height;

        _frame = av_frame_alloc();
        if (_frame == null)
            throw new Exception("Could not allocate frame");

        _frame->format = (int)_codecContext->pix_fmt;
        _frame->width = _width;
        _frame->height = _height;



        if (av_frame_get_buffer(_frame, 32) < 0)
            throw new Exception("Could not allocate frame buffer");

        _packet = av_packet_alloc();
        if (_packet == null)
            throw new Exception("Could not allocate packet");
    }


    /// <summary>
    /// Кодирует один кадр. <paramref name="yuv420"/> — упакованный planar YUV420P
    /// (Y-плоскость <c>width*height</c>, затем U и V по <c>(width/2)*(height/2)</c>,
    /// без padding). Данные копируются во внутренний <see cref="AVFrame"/> с учётом
    /// linesize. Возвращает закодированный пакет или <c>null</c>, если кодер ещё
    /// не отдал данные (EAGAIN).
    /// </summary>
    public PooledMediaPacket? EncodeFrame(ReadOnlySpan<byte> yuv420, long pts)
    {
        if (av_frame_make_writable(_frame) < 0)
            throw new Exception("Frame is not writable");

        WritePlanes(yuv420);
        _frame->pts = pts;

        int ret = avcodec_send_frame(_codecContext, _frame);
        if (ret < 0)
            throw new Exception($"Error sending frame to encoder: {ret}");

        while (ret >= 0)
        {
            ret = avcodec_receive_packet(_codecContext, _packet);
            if (ret == AVERROR(ffmpeg.EAGAIN) || ret == AVERROR(ffmpeg.AVERROR_EOF))
            {
                return null;
            }
            else if (ret < 0)
            {
                throw new Exception($"Error receiving packet from encoder: {ret}");
            }

            var encodedData = PooledMediaPacket.Create(
                new ReadOnlySpan<byte>(_packet->data, _packet->size),
                _codecType, 0,
                GetTicksFromPacket(_packet->pts),
                (_packet->flags & ffmpeg.AV_PKT_FLAG_KEY) > 0);
            av_packet_unref(_packet);
            return encodedData;
        }

        return null;
    }

    /// <summary> Сбрасывает внутренние буферы кодера (после seek / restart). </summary>
    public void Reset()
    {
        avcodec_flush_buffers(_codecContext);
    }

    /// <summary> Flush кодера: отправляет null-фрейм и выгребает оставшиеся пакеты. </summary>
    public void Flush()
    {
        if (avcodec_send_frame(_codecContext, null) < 0)
            return;

        while (avcodec_receive_packet(_codecContext, _packet) >= 0)
            av_packet_unref(_packet);
    }

    /// <summary>
    /// Копирует упакованный YUV420P во внутренний <see cref="AVFrame"/> по плоскостям
    /// с учётом linesize (упаковка от <c>FrameGenerator</c> без stride-паддинга).
    /// </summary>
    private void WritePlanes(ReadOnlySpan<byte> yuv420)
    {
        byte* yPlane = _frame->data[0];
        int yLinesize = _frame->linesize[0];
        for (int y = 0; y < _height; y++)
        {
            yuv420.Slice(y * _width, _width)
                .CopyTo(new Span<byte>(yPlane + y * yLinesize, _width));
        }

        int halfW = _width / 2;
        int halfH = _height / 2;
        int uvOffset = _width * _height;

        byte* cbPlane = _frame->data[1];
        int cbLinesize = _frame->linesize[1];
        for (int y = 0; y < halfH; y++)
        {
            yuv420.Slice(uvOffset + y * halfW, halfW)
                .CopyTo(new Span<byte>(cbPlane + y * cbLinesize, halfW));
        }

        byte* crPlane = _frame->data[2];
        int crLinesize = _frame->linesize[2];
        int vOffset = uvOffset + halfW * halfH;
        for (int y = 0; y < halfH; y++)
        {
            yuv420.Slice(vOffset + y * halfW, halfW)
                .CopyTo(new Span<byte>(crPlane + y * crLinesize, halfW));
        }
    }

    private long GetTicksFromPacket(long pts)
    {
        var timebase = ffmpeg.av_q2d(_codecContext->time_base);
        return (long)(timebase * TimeSpan.TicksPerSecond * pts);
    }

    public void Dispose()
    {
        if (_disposedValue)
            return;

        if (_codecContext != null)
            fixed (AVCodecContext** codecContextPtr = &_codecContext)
                avcodec_free_context(codecContextPtr);

        if (_frame != null)
            fixed (AVFrame** framePtr = &_frame)
                av_frame_free(framePtr);

        if (_packet != null)
            fixed (AVPacket** packetPtr = &_packet)
                av_packet_free(packetPtr);

        _disposedValue = true;
        GC.SuppressFinalize(this);
    }
}
