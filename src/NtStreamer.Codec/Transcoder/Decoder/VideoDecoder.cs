using FFmpeg.AutoGen;
using Microsoft.Extensions.Logging;
using NtStreamer.Codec.Transcoder.Models;
using NtStreamer.Codec.Transcoder.Types;
using NtStreamer.Codec.Demuxer.FFmpegUtils;

namespace NtStreamer.Codec.Transcoder.Decoder;

/// <summary>
/// Video decoder. Not a pipeline block by itself: it is driven by <see cref="VideoTranscoder"/>, which
/// re-opens it if the source codec changes mid-stream.
/// </summary>
public sealed unsafe class VideoDecoder : IDisposable
{
    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger _logger;

    private AvCodecContextWrapper? _codecContext;
    private BufferRefWrapper? _hwFramesCtx;
    private MediaFrame _frame = MediaFrame.CreateFlushFrame();
    private bool _keyFrameRequired = true;
    private bool _disposed;

    public VideoDecoder(ILoggerFactory loggerFactory)
    {
        _loggerFactory = loggerFactory;
        _logger = loggerFactory.CreateLogger<VideoDecoder>();
    }

    public bool IsInitialized => _codecContext != null;

    /// <summary> The frames pool the decoder was opened with. May be null: then the decoder allocates its own pool. </summary>
    public BufferRefWrapper? HwFramesCtx => _hwFramesCtx;

    /// <summary> The frame parameters expected from the decoder. The real ones are read from each frame. </summary>
    public FrameParameter? DecodedFrame { get; private set; }

    public bool ReceivedEof { get; private set; }

    public void Initialize(DecoderParameter parameter, bool preallocateHwFrames = true)
    {
        DisposeCodec();

        _codecContext = DecoderFactory.CreateVideoDecoderContext(
            _loggerFactory, parameter, out var frameParameter, out var hwFramesCtx, preallocateHwFrames);
        _hwFramesCtx = hwFramesCtx;
        DecodedFrame = frameParameter;
        _keyFrameRequired = true;
        ReceivedEof = false;
    }

    /// <summary>
    /// Feeds a packet to the decoder. Packets before the first key frame are skipped (nothing to decode from).
    /// </summary>
    /// <returns>
    /// <see langword="false"/> when the decoder did not accept the packet: drain frames and re-send the same packet.
    /// </returns>
    public bool SendPacket(FfMediaPacket packet)
    {
        if (_codecContext == null)
            return false;

        if (_keyFrameRequired)
        {
            if (!packet.IsKeyPacket)
                return true;

            _keyFrameRequired = false;
        }

        var ret = ffmpeg.avcodec_send_packet(_codecContext, packet);
        if (ret >= 0)
            return true;

        if (ret == ffmpeg.AVERROR(ffmpeg.EAGAIN))
            return false;

        _logger.LogDebug("Video decoder rejected packet: {Error}", StringConverter.DecodeMessage(ret));
        return true;
    }

    /// <summary> Signals end-of-stream so remaining frames can be drained. </summary>
    public void SendEof()
    {
        if (_codecContext != null)
            ffmpeg.avcodec_send_packet(_codecContext, null);
    }

    /// <summary> The next decoded frame, or null when there are no more. The caller disposes the frame. </summary>
    public MediaFrame? ReceiveFrame(out bool failed)
    {
        failed = false;
        if (_codecContext == null)
            return null;

        var ret = ffmpeg.avcodec_receive_frame(_codecContext, _frame);
        if (ret == ffmpeg.AVERROR_EOF)
        {
            ReceivedEof = true;
            return null;
        }

        if (ret != 0)
        {
            _frame.Wipe();
            if (ret != ffmpeg.AVERROR(ffmpeg.EAGAIN))
            {
                failed = true;
                _logger.LogDebug("Video decoder failed to produce a frame: {Error}", StringConverter.DecodeMessage(ret));
            }

            return null;
        }

        // YUVJ* is long deprecated: normalize so filters and encoders don't complain about the format.
        if (_frame.PixelFormat == AVPixelFormat.AV_PIX_FMT_YUVJ420P)
            _frame.PixelFormat = AVPixelFormat.AV_PIX_FMT_YUV420P;

        // Carry the presentation timestamp forward for the encoder. Prefer the frame PTS; fall back to the
        // best-effort timestamp when the decoder did not propagate one (both are in the input packet's units —
        // TimeSpan ticks, as set when the packet was created).
        if (_frame.Pointer->pts == ffmpeg.AV_NOPTS_VALUE)
            _frame.Pointer->pts = _frame.Pointer->best_effort_timestamp;

        var decoded = _frame;
        _frame = MediaFrame.CreateFlushFrame();
        return decoded;
    }

    private void DisposeCodec()
    {
        if (_codecContext == null)
            return;

        // The context holds its own reference to the frames pool, so close it first.
        _codecContext.Dispose();
        _codecContext = null;

        _hwFramesCtx?.Dispose();
        _hwFramesCtx = null;
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        DisposeCodec();
        _frame.Dispose();
    }
}
