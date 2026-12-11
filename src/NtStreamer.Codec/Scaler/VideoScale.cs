using FFmpeg.AutoGen;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NtStreamer.Codec.Demuxer.FFmpegUtils;
using NtStreamer.Codec.Types;

namespace NtStreamer.Codec.Scaler;

/// <summary>
/// Ресайзит видео-кадры в целевое разрешение через ffmpeg filter graph (видео-аналог AudioResampler:
/// создаётся один раз, переинициализируется при смене формы кадра). Предпочитает hw-скейлер под
/// устройство кадра (scale_cuda / scale_qsv), иначе software scale. Заменяет sws_scale из VideoEncoder
/// </summary>
internal sealed unsafe class VideoScale : IDisposable
{
    private readonly ILogger _logger;

    private AVFilterGraph* _graph;
    private AVFilterContext* _bufferSrc;
    private AVFilterContext* _bufferSink;
    private VideoFrame _outputFrame = VideoFrame.CreateEmpty();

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

    /// <summary>true, если кадр такого размера не требует скейла</summary>
    public bool IsPassthrough(int width, int height) => width == OutputWidth && height == OutputHeight;

    /// <summary>(Пере)страивает граф под форму входа и целевой размер. Дешёвый no-op, если ничего не изменилось</summary>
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

        var scaleName = srcFormat switch
        {
            AVPixelFormat.AV_PIX_FMT_CUDA => "scale_cuda",
            AVPixelFormat.AV_PIX_FMT_QSV => "scale_qsv",
            _ => "scale",
        };

        try
        {
            var args = $"video_size={srcWidth}x{srcHeight}:pix_fmt={(int)srcFormat}:time_base=1/1000000:pixel_aspect=1/1";

            _bufferSrc = ffmpeg.avfilter_graph_alloc_filter(_graph, ffmpeg.avfilter_get_by_name("buffer"), "in");
            if (_bufferSrc == null)
                throw new InvalidOperationException("Failed to allocate buffer source for scale filter");

            // Пул hw-кадров привязывается до инициализации: buffer с hw pix_fmt без него не инициализируется.
            if (hwFramesCtx != null)
            {
                var par = ffmpeg.av_buffersrc_parameters_alloc();
                par->hw_frames_ctx = hwFramesCtx.Pointer;
                ffmpeg.av_buffersrc_parameters_set(_bufferSrc, par);
                ffmpeg.av_free(par);
            }

            ffmpeg.avfilter_init_str(_bufferSrc, args)
                .ThrowIfError("Failed to create buffer source for scale filter");

            fixed (AVFilterContext** sinkPtr = &_bufferSink)
                ffmpeg.avfilter_graph_create_filter(sinkPtr, ffmpeg.avfilter_get_by_name("buffersink"), "out", null, null, _graph)
                    .ThrowIfError("Failed to create buffer sink for scale filter");

            BuildGraph($"{scaleName}={dstWidth}:{dstHeight}");
        }
        catch
        {
            // Недостроенный граф не оставляем: следующий Configure с теми же параметрами иначе вернётся сразу.
            DisposeGraph();
            throw;
        }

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
    /// Скейлит один кадр. Владение input остаётся у вызывающего; 
    /// Возвращённый кадр тоже его и должен быть освобождён. null при ошибке
    /// </summary>
    public VideoFrame? Process(VideoFrame input)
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
        _outputFrame = VideoFrame.CreateEmpty();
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
