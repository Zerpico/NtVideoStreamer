using FFmpeg.AutoGen;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NtStreamer.Codec.Demuxer.FFmpegUtils;
using NtStreamer.Codec.Transcoder.Types;

namespace NtStreamer.Codec.Transcoder.Scaler;

/// <summary>
/// Resizes video frames to a target resolution using an FFmpeg filter graph. This is the video counterpart of
/// <see cref="AudioResampler"/>: it is created once and re-initialized when the input frame shape changes.
/// <para>
/// It prefers the hardware scaler matching the frame's device (<c>scale_cuda</c> / <c>scale_qsv</c>) so scaling stays
/// on the GPU with no CPU round-trip, and falls back to the software <c>scale</c> filter. It replaces the
/// <c>sws_scale</c> resize path that used to live inside <see cref="Encoder.VideoEncoder"/>.
/// </para>
/// </summary>
internal sealed unsafe class VideoScale : IDisposable
{
    private readonly ILogger _logger;

    private AVFilterGraph* _graph;
    private AVFilterContext* _bufferSrc;
    private AVFilterContext* _bufferSink;
    private MediaFrame _outputFrame = MediaFrame.CreateFlushFrame();

    private int _srcWidth;
    private int _srcHeight;
    private AVPixelFormat _srcFormat = AVPixelFormat.AV_PIX_FMT_NONE;
    private bool _disposed;

    public VideoScale(ILogger? logger = null)
    {
        _logger = logger ?? NullLogger.Instance;
    }

    public bool IsInitialized => _graph != null;

    public int OutputWidth { get; private set; }

    public int OutputHeight { get; private set; }

    /// <summary> True when no scaling is required for a frame of the given size. </summary>
    public bool IsPassthrough(int width, int height) => width == OutputWidth && height == OutputHeight;

    /// <summary>
    /// (Re)builds the graph for the given input shape and target size. Cheap no-op when the input shape and target
    /// have not changed since the last call.
    /// </summary>
    public void Configure(
        int srcWidth,
        int srcHeight,
        AVPixelFormat srcFormat,
        BufferRefWrapper? hwFramesCtx,
        int dstWidth,
        int dstHeight)
    {
        if (_graph != null
            && srcWidth == _srcWidth && srcHeight == _srcHeight && srcFormat == _srcFormat
            && dstWidth == OutputWidth && dstHeight == OutputHeight)
        {
            return;
        }

        DisposeGraph();
        _srcWidth = srcWidth;
        _srcHeight = srcHeight;
        _srcFormat = srcFormat;
        OutputWidth = dstWidth;
        OutputHeight = dstHeight;

        _graph = ffmpeg.avfilter_graph_alloc();
        if (_graph == null)
            throw new InvalidOperationException("Failed to allocate scale filter graph");

        var args = $"video_size={srcWidth}x{srcHeight}:pix_fmt={(int)srcFormat}:time_base=1/1000000:pixel_aspect=1/1";

        var bufferSrc = ffmpeg.avfilter_get_by_name("buffer");
        var bufferSink = ffmpeg.avfilter_get_by_name("buffersink");

        fixed (AVFilterContext** srcPtr = &_bufferSrc)
            ffmpeg.avfilter_graph_create_filter(srcPtr, bufferSrc, "in", args, null, _graph)
                .ThrowIfError("Failed to create buffer source for scale filter");

        // Bind the hardware frames pool so a hardware scaler can operate on GPU surfaces without a CPU download.
        if (hwFramesCtx != null)
        {
            var par = ffmpeg.av_buffersrc_parameters_alloc();
            par->hw_frames_ctx = hwFramesCtx.Pointer;
            ffmpeg.av_buffersrc_parameters_set(_bufferSrc, par);
            ffmpeg.av_free(par);
        }

        fixed (AVFilterContext** sinkPtr = &_bufferSink)
            ffmpeg.avfilter_graph_create_filter(sinkPtr, bufferSink, "out", null, null, _graph)
                .ThrowIfError("Failed to create buffer sink for scale filter");

        var scaleName = srcFormat switch
        {
            AVPixelFormat.AV_PIX_FMT_CUDA => "scale_cuda",
            AVPixelFormat.AV_PIX_FMT_QSV => "scale_qsv",
            _ => "scale",
        };

        BuildGraph($"{scaleName}={dstWidth}:{dstHeight}");

        _logger.LogInformation("Video scaler configured: {W}x{H} -> {TW}x{TH} ({Filter})",
            srcWidth, srcHeight, dstWidth, dstHeight, scaleName);
    }

    private void BuildGraph(string filterSpec)
    {
        var outputs = ffmpeg.avfilter_inout_alloc();
        var inputs = ffmpeg.avfilter_inout_alloc();
        try
        {
            outputs->name = ffmpeg.av_strdup("in");
            outputs->filter_ctx = _bufferSrc;
            outputs->pad_idx = 0;
            outputs->next = null;

            inputs->name = ffmpeg.av_strdup("out");
            inputs->filter_ctx = _bufferSink;
            inputs->pad_idx = 0;
            inputs->next = null;

            ffmpeg.avfilter_graph_parse_ptr(_graph, filterSpec, &inputs, &outputs, null)
                .ThrowIfError("Failed to parse scale filter graph");
            ffmpeg.avfilter_graph_config(_graph, null)
                .ThrowIfError("Failed to configure scale filter graph");
        }
        finally
        {
            ffmpeg.avfilter_inout_free(&inputs);
            ffmpeg.avfilter_inout_free(&outputs);
        }
    }

    /// <summary>
    /// Scales a single frame. The caller keeps ownership of <paramref name="input"/>; the returned frame is owned by
    /// the caller and must be disposed. Returns null on failure.
    /// </summary>
    public MediaFrame? Process(MediaFrame input)
    {
        if (_graph == null)
            throw new InvalidOperationException("Video scaler not configured");

        // 4 == AV_BUFFERSRC_FLAG_KEEP_REF: keep a reference so the caller still owns the input frame.
        const int keepRef = 4;
        if (ffmpeg.av_buffersrc_add_frame_flags(_bufferSrc, input, keepRef) < 0)
            return null;

        var ret = ffmpeg.av_buffersink_get_frame(_bufferSink, _outputFrame);
        if (ret < 0)
        {
            _outputFrame.Wipe();
            return null;
        }

        var output = _outputFrame;
        _outputFrame = MediaFrame.CreateFlushFrame();
        return output;
    }

    private void DisposeGraph()
    {
        if (_graph != null)
        {
            fixed (AVFilterGraph** ptr = &_graph)
                ffmpeg.avfilter_graph_free(ptr);
            _graph = null;
            _bufferSrc = null;
            _bufferSink = null;
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        DisposeGraph();
        _outputFrame.Dispose();
    }
}
