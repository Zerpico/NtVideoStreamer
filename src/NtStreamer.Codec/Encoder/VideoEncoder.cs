using FFmpeg.AutoGen;
using Microsoft.Extensions.Logging;
using NtStreamer.Codec.Demuxer.FFmpegUtils;
using NtStreamer.Codec.Demuxer.Helpers;
using NtStreamer.Codec.Models;
using NtStreamer.Codec.Scaler;
using NtStreamer.Codec.Types;
using NtStreamer.Core.Abstractions.Codecs;
using NtStreamer.Core.Models;

namespace NtStreamer.Codec.Encoder;

/// <summary>
/// The single video encoder used across the whole codebase. Driven directly by <see cref="VideoTranscoder"/> (which
/// feeds it decoded <see cref="VideoFrame"/>s) and, via the byte-array <see cref="IMediaEncoder"/> contract, by
/// producers that hand it raw YUV420P buffers (e.g. the test-pattern generator). Handles moving frames between CPU
/// and GPU and rescaling as required (this is what makes the hybrid "hardware decode + software encode" path work).
/// </summary>
internal sealed unsafe class VideoEncoder : IMediaEncoder
{
    /// <summary> Time base of the incoming frame PTS: TimeSpan ticks (1 tick = 100 ns => 10,000,000 per second). </summary>
    private static readonly AVRational TickTimeBase = new() { num = 1, den = (int)TimeSpan.TicksPerSecond };

    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger _logger;

    private AvCodecContextWrapper? _context;
    private AvCodecParametersWrapper? _codecParameters;
    private BufferRefWrapper? _hwFramesCtx;

    private VideoFrame? _hwFrame;
    private VideoFrame? _swFrame;
    private VideoFrame? _transferFrame;
    private VideoFrame? _inputFrame;
    private FfMediaPacket _packet = FfMediaPacket.AllocateEmpty();
    private SwsContext* _swsContext;
    private VideoScale? _scale;
    private AVPixelFormat _swFormat;

    // Buffers output packets when driven through the single-packet IMediaEncoder contract.
    private readonly Queue<PooledMediaPacket> _pending = new();
    private bool _disposed;

    public VideoEncoder(ILoggerFactory loggerFactory)
    {
        _loggerFactory = loggerFactory;
        _logger = loggerFactory.CreateLogger<VideoEncoder>();
    }

    public bool IsInitialized => _context != null;

    public AVCodecID CodecId { get; private set; }

    public int Width => _context?.Width ?? 0;

    public int Height => _context?.Height ?? 0;

    /// <summary> The encoder time base, needed to convert output packet timestamps back to real time. </summary>
    public AVRational TimeBase => _context?.TimeBase ?? new AVRational { num = 1, den = 1 };

    // ── IMediaEncoder ────────────────────────────────────────────────────────
    public EncoderConfig EncoderConfig { get; private set; } = new VideoEncoderConfig(0, 0, 0);

    public CodecType CodecType { get; private set; } = CodecType.NONE;

    public void Initialize(EncoderParameter parameters, BufferRefWrapper? decoderHwFramesCtx)
    {
        DisposeCodec();

        _context = EncoderFactory.CreateVideoEncoderContext(
            _loggerFactory, parameters, decoderHwFramesCtx, out var codecParameters, out var hwFramesCtx);
        _codecParameters = codecParameters;
        _hwFramesCtx = hwFramesCtx;
        CodecId = parameters.CodecId;
        CodecType = CodecId.ToCodecType();
        EncoderConfig = new VideoEncoderConfig(
            parameters.FrameParameter.Width, parameters.FrameParameter.Height, parameters.Fps > 0 ? parameters.Fps : 25);

        if (_context.Pointer->hw_frames_ctx != null)
        {
            var framesCtx = (AVHWFramesContext*)_context.Pointer->hw_frames_ctx->data;
            _swFormat = framesCtx->sw_format;
            _hwFrame = VideoFrame.CreateEmpty();
            ffmpeg.av_hwframe_get_buffer(_context.Pointer->hw_frames_ctx, _hwFrame, 0)
                .ThrowIfError("Failed to allocate hardware frame in encoder");
        }
        else
        {
            _swFormat = _context.PixelFormat;
        }
    }

    /// <summary> The codec extradata (e.g. SPS/PPS) produced by the encoder, or empty when there is none. </summary>
    public byte[] GetExtradata() => _codecParameters?.GetExtradata() ?? [];

    /// <summary>
    /// <see cref="IMediaEncoder"/> entry point for byte-array producers (e.g. the generator). <paramref name="ptsTicks"/>
    /// is the presentation timestamp in TimeSpan ticks. Encodes one raw, tightly-packed planar YUV420P frame and
    /// returns a single packet; any extra packets are buffered and returned on subsequent calls.
    /// </summary>
    PooledMediaPacket? IMediaEncoder.EncodeFrame(ReadOnlySpan<byte> rawFrame, long ptsTicks)
    {
        if (_context == null || _context.IsDisposed)
            return null;

        var inputFormat = IsPlanarYuv420(_swFormat) ? _swFormat : AVPixelFormat.AV_PIX_FMT_YUV420P;
        _inputFrame ??= VideoFrame.CreateFrame(_context.Width, _context.Height, inputFormat);

        if (ffmpeg.av_frame_make_writable(_inputFrame) < 0)
            return null;

        WriteYuv420Planes(_inputFrame, rawFrame, _context.Width, _context.Height);
        _inputFrame.Pts = ptsTicks;

        foreach (var packet in Encode(_inputFrame, CancellationToken.None, out _))
        {
            var pooled = ToPooled(packet);
            packet.Dispose();
            if (pooled != null)
                _pending.Enqueue(pooled);
        }

        return _pending.Count > 0 ? _pending.Dequeue() : null;
    }

    void IMediaEncoder.Flush()
    {
        foreach (var packet in Flush(CancellationToken.None))
        {
            var pooled = ToPooled(packet);
            packet.Dispose();
            if (pooled != null)
                _pending.Enqueue(pooled);
        }
    }

    void IMediaEncoder.Reset()
    {
        Reset();
        while (_pending.Count > 0)
            _pending.Dequeue().Dispose();
    }

    /// <summary> Converts an encoder output packet to a pipeline <see cref="PooledMediaPacket"/> (stream index 0). </summary>
    private PooledMediaPacket? ToPooled(FfMediaPacket encoded)
    {
        var data = encoded.Data;
        if (data.IsEmpty)
            return null;

        var timestamp = encoded.CodecTimeBase != null
            ? encoded.Timestamp.ToTimeSpanExact(encoded.CodecTimeBase.Value)
            : TimeSpan.FromTicks(encoded.Timestamp);

        return PooledMediaPacket.Create(data, CodecType, 0, timestamp, encoded.IsKeyPacket);
    }

    /// <summary> Encodes a frame. The frame stays with the caller; the returned packets transfer to it. </summary>
    public List<FfMediaPacket> Encode(VideoFrame frame, CancellationToken cancellationToken, out bool failed)
    {
        var packets = new List<FfMediaPacket>();
        failed = false;
        if (_context == null || _context.IsDisposed)
            return packets;

        // Resize first (on the GPU when possible), then move between CPU/GPU and convert format as needed.
        var scaled = ScaleIfNeeded(frame);
        try
        {
            var convertFrame = PrepareFrame(scaled ?? frame);
            convertFrame->pict_type = AVPictureType.AV_PICTURE_TYPE_NONE;

            // Input frame PTS is expressed in TimeSpan ticks (the pipeline's unit). The encoder counts PTS in its own
            // time base, so rescale before sending; otherwise libx264 treats the huge tick value as a frame number and
            // the output timestamps blow up. The reverse rescale happens in VideoTranscoder via CodecTimeBase.
            if (convertFrame->pts != ffmpeg.AV_NOPTS_VALUE)
                convertFrame->pts = ffmpeg.av_rescale_q(convertFrame->pts, TickTimeBase, _context.TimeBase);

            var sendRet = ffmpeg.avcodec_send_frame(_context, convertFrame);
            if (sendRet < 0)
            {
                failed = true;
                _logger.LogWarning("Video encoder rejected frame: {Error}", StringConverter.DecodeMessage(sendRet));
            }

            failed |= !Drain(packets, cancellationToken);
            return packets;
        }
        finally
        {
            scaled?.Dispose();
        }
    }

    /// <summary>
    /// Scales the frame to the encoder resolution when it differs, using the hardware scaler when the frame lives on
    /// the GPU (no CPU round-trip). Returns null when no scaling is needed. This replaces the old sws_scale resize.
    /// </summary>
    private VideoFrame? ScaleIfNeeded(VideoFrame frame)
    {
        if (_context == null)
            return null;

        if (frame.Width == _context.Width && frame.Height == _context.Height)
            return null;

        _scale ??= new VideoScale(_loggerFactory.CreateLogger<VideoScale>());

        BufferRefWrapper? framesCtx = null;
        if (frame.HwFramesCtx != null)
            framesCtx = new BufferRefWrapper(ffmpeg.av_buffer_ref(frame.HwFramesCtx));

        try
        {
            _scale.Configure(frame.Width, frame.Height, frame.PixelFormat, framesCtx, _context.Width, _context.Height);
        }
        finally
        {
            framesCtx?.Dispose();
        }

        var scaled = _scale.Process(frame);
        if (scaled == null)
            _logger.LogWarning("Video scaler failed to produce a frame");

        return scaled;
    }

    /// <summary> Discards the encoder's buffered state (e.g. after a seek / restart). </summary>
    public void Reset()
    {
        if (_context is { IsDisposed: false })
            ffmpeg.avcodec_flush_buffers(_context);
    }

    /// <summary> Drains everything left in the encoder buffer. </summary>
    public List<FfMediaPacket> Flush(CancellationToken cancellationToken)
    {
        var packets = new List<FfMediaPacket>();
        if (_context == null || _context.IsDisposed)
            return packets;

        ffmpeg.avcodec_send_frame(_context, null);
        Drain(packets, cancellationToken);
        ffmpeg.avcodec_flush_buffers(_context);
        return packets;
    }

    private bool Drain(List<FfMediaPacket> packets, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            var ret = ffmpeg.avcodec_receive_packet(_context, _packet);
            if (ret != 0)
            {
                if (ret == ffmpeg.AVERROR(ffmpeg.EAGAIN) || ret == ffmpeg.AVERROR_EOF)
                    return true;

                _logger.LogWarning("Video encoder failed to produce a packet: {Error}", StringConverter.DecodeMessage(ret));
                return false;
            }

            _packet.MediaType = AVMediaType.AVMEDIA_TYPE_VIDEO;
            _packet.VideoCodecType = CodecId.ToCodecType();
            _packet.CodecTimeBase = _context!.TimeBase;
            packets.Add(_packet);
            _packet = FfMediaPacket.AllocateEmpty();
        }

        return true;
    }

    /// <summary>
    /// Brings the frame into the form the encoder expects: moves it between CPU/GPU and converts the pixel format.
    /// Resolution is already handled by <see cref="ScaleIfNeeded"/>, so no resizing happens here.
    /// </summary>
    private AVFrame* PrepareFrame(VideoFrame frame)
    {
        // Hardware encoder, frame in system memory -> upload to GPU.
        if (_hwFrame != null && !IsHardwareFrame(frame.PixelFormat))
        {
            if (frame.PixelFormat != _swFormat)
            {
                _swFrame ??= VideoFrame.CreateFrame(frame.Width, frame.Height, _swFormat);
                _swsContext = SwsGetCachedContext(_swsContext, frame, _swFrame);

                ffmpeg.sws_scale(_swsContext,
                    frame.Pointer->data, frame.Pointer->linesize, 0, frame.Height,
                    _swFrame.Pointer->data, _swFrame.Pointer->linesize);

                TransferToHw(_hwFrame, _swFrame.Pointer);
            }
            else
            {
                TransferToHw(_hwFrame, frame.Pointer);
            }

            ffmpeg.av_frame_copy_props(_hwFrame, frame.Pointer);
            return _hwFrame;
        }

        // Software encoder, frame on GPU -> download (this is the hybrid hardware-decode/software-encode path).
        // The landing frame is allocated in the pool's real sw_format (what av_hwframe_transfer_data produces,
        // usually NV12); downloading NV12 straight into a YUV420P-sized frame corrupts chroma (the UV plane overflows
        // the U plane and the V plane is left zeroed -> green picture). Convert only when the encoder wants a layout
        // the downloaded frame doesn't have.
        if (_hwFrame == null && IsHardwareFrame(frame.PixelFormat))
        {
            var swFormat = FrameSwFormat(frame);
            _transferFrame = EnsureFrame(_transferFrame, frame.Width, frame.Height, swFormat);
            TransferToSw(_transferFrame, frame.Pointer);

            // The encoder was opened on the downloaded format when it supports it: hand the frame over unchanged.
            if (_transferFrame.PixelFormat == _context!.PixelFormat)
            {
                ffmpeg.av_frame_copy_props(_transferFrame, frame.Pointer);
                return _transferFrame;
            }

            _swFrame = EnsureFrame(_swFrame, frame.Width, frame.Height, _context.PixelFormat);
            _swsContext = SwsGetCachedContext(_swsContext, _transferFrame, _swFrame);
            ffmpeg.sws_scale(_swsContext,
                _transferFrame.Pointer->data, _transferFrame.Pointer->linesize, 0, _transferFrame.Height,
                _swFrame.Pointer->data, _swFrame.Pointer->linesize);

            ffmpeg.av_frame_copy_props(_swFrame, frame.Pointer);
            return _swFrame;
        }

        // Both on GPU but different accelerators -> route through system memory in each pool's own sw_format.
        // Reaching this branch means the encoder is hardware, so _hwFrame is non-null.
        if (IsHardwareFrame(frame.PixelFormat) && IsHardwareFrame(_context!.PixelFormat) &&
            frame.PixelFormat != _context.PixelFormat)
        {
            _transferFrame = EnsureFrame(_transferFrame, frame.Width, frame.Height, FrameSwFormat(frame));
            TransferToSw(_transferFrame, frame.Pointer);

            if (_transferFrame.PixelFormat != _swFormat)
            {
                _swFrame = EnsureFrame(_swFrame, frame.Width, frame.Height, _swFormat);
                _swsContext = SwsGetCachedContext(_swsContext, _transferFrame, _swFrame);
                ffmpeg.sws_scale(_swsContext,
                    _transferFrame.Pointer->data, _transferFrame.Pointer->linesize, 0, _transferFrame.Height,
                    _swFrame.Pointer->data, _swFrame.Pointer->linesize);

                TransferToHw(_hwFrame!, _swFrame.Pointer);
            }
            else
            {
                TransferToHw(_hwFrame!, _transferFrame.Pointer);
            }

            ffmpeg.av_frame_copy_props(_hwFrame!, frame.Pointer);
            return _hwFrame!;
        }

        //if (EncoderConfig.
        // Both on CPU but the format differs from what the encoder wants -> convert (same resolution).
        if (NeedFormatConversion(frame.PixelFormat, _context!.PixelFormat))
        {
            _swFrame ??= VideoFrame.CreateFrame(frame.Width, frame.Height, _context.PixelFormat);
            _swsContext = SwsGetCachedContext(_swsContext, frame, _swFrame);

            ffmpeg.sws_scale(_swsContext,
                frame.Pointer->data, frame.Pointer->linesize, 0, frame.Height,
                _swFrame.Pointer->data, _swFrame.Pointer->linesize);

            ffmpeg.av_frame_copy_props(_swFrame, frame.Pointer);
            return _swFrame;
        }

        return frame.Pointer;
    }

    /// <summary> The CPU pixel format the frame's hardware pool downloads to (NV12 in practice for every hwaccel). </summary>
    private static AVPixelFormat FrameSwFormat(VideoFrame frame)
    {
        if (frame.HwFramesCtx != null)
        {
            var framesCtx = (AVHWFramesContext*)frame.HwFramesCtx->data;
            if (framesCtx->sw_format != AVPixelFormat.AV_PIX_FMT_NONE)
                return framesCtx->sw_format;
        }

        return AVPixelFormat.AV_PIX_FMT_NV12;
    }

    /// <summary> Reallocates the frame only when it is absent or has the wrong geometry/format. </summary>
    private static VideoFrame EnsureFrame(VideoFrame? frame, int width, int height, AVPixelFormat format)
    {
        if (frame != null && !frame.IsDisposed &&
            frame.Width == width && frame.Height == height && frame.PixelFormat == format)
            return frame;

        frame?.Dispose();
        return VideoFrame.CreateFrame(width, height, format);
    }

    /// <summary> GPU -> CPU. <paramref name="dst"/> must be laid out in the source pool's sw_format. </summary>
    private void TransferToSw(VideoFrame dst, AVFrame* src)
    {
        var ret = ffmpeg.av_hwframe_transfer_data(dst, src, 0);
        if (ret < 0)
            _logger.LogError("Hardware frame download failed: {Error}", StringConverter.DecodeMessage(ret));
    }

    /// <summary> CPU -> GPU. <paramref name="src"/> must be laid out in the destination pool's sw_format. </summary>
    private void TransferToHw(AVFrame* dst, AVFrame* src)
    {
        var ret = ffmpeg.av_hwframe_transfer_data(dst, src, 0);
        if (ret < 0)
            _logger.LogError("Hardware frame upload failed: {Error}", StringConverter.DecodeMessage(ret));
    }

    private void DisposeCodec()
    {
        _context?.Dispose();
        _context = null;

        _codecParameters?.Dispose();
        _codecParameters = null;

        _hwFramesCtx?.Dispose();
        _hwFramesCtx = null;

        _hwFrame?.Dispose();
        _hwFrame = null;

        _swFrame?.Dispose();
        _swFrame = null;

        _transferFrame?.Dispose();
        _transferFrame = null;

        _inputFrame?.Dispose();
        _inputFrame = null;

        if (_swsContext != null)
        {
            ffmpeg.sws_freeContext(_swsContext);
            _swsContext = null;
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        DisposeCodec();
        _scale?.Dispose();
        _scale = null;
        _packet.Dispose();

        while (_pending.Count > 0)
            _pending.Dequeue().Dispose();
    }

    /// <summary>
    /// Copies a tightly-packed planar YUV420P buffer (Y plane w*h, then U and V at (w/2)*(h/2), no padding) into the
    /// frame's planes honoring each plane's linesize.
    /// </summary>
    /// <summary>
    /// 3-плоскостной planar YUV 4:2:0 (Y + Cb + Cr), в который можно писать сырые байты
    /// генератора без конвертации. NV12/P010 сюда не входят (у них 2 плоскости).
    /// </summary>
    private static bool IsPlanarYuv420(AVPixelFormat format) =>
        format is AVPixelFormat.AV_PIX_FMT_YUV420P or AVPixelFormat.AV_PIX_FMT_YUVJ420P;

    private static void WriteYuv420Planes(VideoFrame frame, ReadOnlySpan<byte> yuv420, int width, int height)
    {
        var ptr = frame.Pointer;

        byte* yPlane = ptr->data[0];
        int yLinesize = ptr->linesize[0];
        for (int y = 0; y < height; y++)
            yuv420.Slice(y * width, width).CopyTo(new Span<byte>(yPlane + y * yLinesize, width));

        int halfW = width / 2;
        int halfH = height / 2;
        int uvOffset = width * height;

        byte* cbPlane = ptr->data[1];
        int cbLinesize = ptr->linesize[1];
        for (int y = 0; y < halfH; y++)
            yuv420.Slice(uvOffset + y * halfW, halfW).CopyTo(new Span<byte>(cbPlane + y * cbLinesize, halfW));

        byte* crPlane = ptr->data[2];
        int crLinesize = ptr->linesize[2];
        int vOffset = uvOffset + halfW * halfH;
        for (int y = 0; y < halfH; y++)
            yuv420.Slice(vOffset + y * halfW, halfW).CopyTo(new Span<byte>(crPlane + y * crLinesize, halfW));
    }

    private static SwsContext* SwsGetCachedContext(SwsContext* swsContext, VideoFrame srcFrame, VideoFrame dstFrame)
    {
        return ffmpeg.sws_getCachedContext(swsContext,
            srcFrame.Width, srcFrame.Height, srcFrame.PixelFormat,
            dstFrame.Width, dstFrame.Height, dstFrame.PixelFormat,
            ffmpeg.SWS_BILINEAR, null, null, null);
    }

    private static bool NeedFormatConversion(AVPixelFormat src, AVPixelFormat dst) =>
        src != dst && !IsHardwareFrame(src) && !IsHardwareFrame(dst);

    private static bool IsHardwareFrame(AVPixelFormat format) =>
        format is AVPixelFormat.AV_PIX_FMT_DXVA2_VLD
            or AVPixelFormat.AV_PIX_FMT_D3D11
            or AVPixelFormat.AV_PIX_FMT_CUDA
            or AVPixelFormat.AV_PIX_FMT_QSV
            or AVPixelFormat.AV_PIX_FMT_VAAPI;
}
