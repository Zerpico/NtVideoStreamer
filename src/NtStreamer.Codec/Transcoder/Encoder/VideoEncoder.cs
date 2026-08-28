using FFmpeg.AutoGen;
using Microsoft.Extensions.Logging;
using NtStreamer.Codec.Demuxer.FFmpegUtils;
using NtStreamer.Codec.Transcoder.Models;
using NtStreamer.Codec.Transcoder.Scaler;
using NtStreamer.Codec.Transcoder.Types;
using NtStreamer.Codec.Transcoder.Utils;

namespace NtStreamer.Codec.Transcoder.Encoder;

/// <summary>
/// Video encoder. Driven by <see cref="VideoTranscoder"/>. Handles moving frames between CPU and GPU as required
/// by the selected device (this is what makes the hybrid "hardware decode + software encode" path work).
/// </summary>
public sealed unsafe class VideoEncoder : IDisposable
{
    /// <summary> Time base of the incoming frame PTS: TimeSpan ticks (1 tick = 100 ns => 10,000,000 per second). </summary>
    private static readonly AVRational TickTimeBase = new() { num = 1, den = (int)TimeSpan.TicksPerSecond };

    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger _logger;

    private AvCodecContextWrapper? _context;
    private AvCodecParametersWrapper? _codecParameters;
    private BufferRefWrapper? _hwFramesCtx;

    private MediaFrame? _hwFrame;
    private MediaFrame? _swFrame;
    private FfMediaPacket _packet = FfMediaPacket.AllocateEmpty();
    private SwsContext* _swsContext;
    private VideoScale? _scale;
    private AVPixelFormat _swFormat;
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

    public void Initialize(EncoderParameter parameters, BufferRefWrapper? decoderHwFramesCtx)
    {
        DisposeCodec();

        _context = EncoderFactory.CreateVideoEncoderContext(
            _loggerFactory, parameters, decoderHwFramesCtx, out var codecParameters, out var hwFramesCtx);
        _codecParameters = codecParameters;
        _hwFramesCtx = hwFramesCtx;
        CodecId = parameters.CodecId;

        if (_context.Pointer->hw_frames_ctx != null)
        {
            var framesCtx = (AVHWFramesContext*)_context.Pointer->hw_frames_ctx->data;
            _swFormat = framesCtx->sw_format;
            _hwFrame = MediaFrame.CreateFlushFrame();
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

    /// <summary> Encodes a frame. The frame stays with the caller; the returned packets transfer to it. </summary>
    public List<FfMediaPacket> Encode(MediaFrame frame, CancellationToken cancellationToken, out bool failed)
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
    private MediaFrame? ScaleIfNeeded(MediaFrame frame)
    {
        if (_context == null)
            return null;

        if (frame.Width == _context.Width && frame.Height == _context.Height)
            return null;

        _scale ??= new VideoScale(_loggerFactory.CreateLogger<VideoScale>());

        BufferRefWrapper? framesCtx = null;
        if (frame.Pointer->hw_frames_ctx != null)
            framesCtx = new BufferRefWrapper(ffmpeg.av_buffer_ref(frame.Pointer->hw_frames_ctx));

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
    private AVFrame* PrepareFrame(MediaFrame frame)
    {
        // Hardware encoder, frame in system memory -> upload to GPU.
        if (_hwFrame != null && !IsHardwareFrame(frame.PixelFormat))
        {
            if (frame.PixelFormat != _swFormat)
            {
                _swFrame ??= MediaFrame.CreateFrame(frame.Width, frame.Height, _swFormat);
                _swsContext = SwsGetCachedContext(_swsContext, frame, _swFrame);

                ffmpeg.sws_scale(_swsContext,
                    frame.Pointer->data, frame.Pointer->linesize, 0, frame.Height,
                    _swFrame.Pointer->data, _swFrame.Pointer->linesize);

                ffmpeg.av_hwframe_transfer_data(_hwFrame, _swFrame.Pointer, 0);
            }
            else
            {
                ffmpeg.av_hwframe_transfer_data(_hwFrame, frame.Pointer, 0);
            }

            ffmpeg.av_frame_copy_props(_hwFrame, frame.Pointer);
            return _hwFrame;
        }

        // Software encoder, frame on GPU -> download (this is the hybrid hardware-decode/software-encode path).
        if (_hwFrame == null && IsHardwareFrame(frame.PixelFormat))
        {
            _swFrame ??= MediaFrame.CreateFrame(_context!.Width, _context.Height, _context.PixelFormat);

            ffmpeg.av_hwframe_transfer_data(_swFrame, frame.Pointer, 0);
            ffmpeg.av_frame_copy_props(_swFrame, frame.Pointer);
            return _swFrame;
        }

        // Both on GPU but different accelerators -> route through system memory.
        if (IsHardwareFrame(frame.PixelFormat) && IsHardwareFrame(_context!.PixelFormat) &&
            frame.PixelFormat != _context.PixelFormat)
        {
            _swFrame ??= MediaFrame.CreateFlushFrame();
            ffmpeg.av_hwframe_transfer_data(_swFrame, frame.Pointer, 0);
            ffmpeg.av_frame_copy_props(_swFrame, frame.Pointer);

            ffmpeg.av_hwframe_transfer_data(_hwFrame, _swFrame.Pointer, 0);
            ffmpeg.av_frame_copy_props(_hwFrame, _swFrame.Pointer);
            return _hwFrame;
        }

        // Both on CPU but the format differs from what the encoder wants -> convert (same resolution).
        if (NeedFormatConversion(frame.PixelFormat, _context!.PixelFormat))
        {
            _swFrame ??= MediaFrame.CreateFrame(frame.Width, frame.Height, _context.PixelFormat);
            _swsContext = SwsGetCachedContext(_swsContext, frame, _swFrame);

            ffmpeg.sws_scale(_swsContext,
                frame.Pointer->data, frame.Pointer->linesize, 0, frame.Height,
                _swFrame.Pointer->data, _swFrame.Pointer->linesize);

            ffmpeg.av_frame_copy_props(_swFrame, frame.Pointer);
            return _swFrame;
        }

        return frame.Pointer;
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
    }

    private static SwsContext* SwsGetCachedContext(SwsContext* swsContext, MediaFrame srcFrame, MediaFrame dstFrame)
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
