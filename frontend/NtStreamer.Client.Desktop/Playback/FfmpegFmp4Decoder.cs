using System;
using System.Buffers;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using FFmpeg.AutoGen;

namespace NtStreamer.Client.Desktop.Playback;

internal sealed unsafe class FfmpegFmp4Decoder : IDisposable
{
    private const int AudioOutputRate = 48000;
    private const int AudioOutputChannels = 2;
    private const int AudioBytesPerSample = 2;
    private const int AudioPlaneCount = 8;
    private const int CatchUpMessages = 16;

    private readonly Fmp4WebSocketStream _stream;
    private readonly Action<DecodedVideoFrame> _onVideoFrame;
    private readonly Func<bool> _canAcceptVideo;
    private readonly Action<DecodedAudioFrame> _onAudioFrame;
    private readonly Action<bool, bool> _onMediaInfo;
    private readonly Action<string> _onAudioError;
    private readonly Action<string> _onError;

    private CancellationTokenSource? _cts;
    private Task? _task;
    private AvioContextRead? _avio;
    private AVFormatContext* _format;
    private AVCodecContext* _video;
    private AVCodecContext* _audio;
    private SwrContext* _swr;
    private SwsContext* _sws;
    private AVPacket* _packet;
    private AVFrame* _frame;
    private AVFrame* _audioFrame;
    private int _videoIndex = -1;
    private int _audioIndex = -1;
    private int _swsWidth;
    private int _swsHeight;
    private AVPixelFormat _swsFormat;
    private AVRational _videoTimeBase;
    private AVRational _audioTimeBase;
    private double _lastPts;
    private double _frameDuration = 0.04;
    private double _audioLastPts;
    private int _swrInputRate;
    private int _swrInputChannels;
    private AVSampleFormat _swrInputFormat;
    private bool _audioFailed;
    private bool _disposed;

    public FfmpegFmp4Decoder(
        Fmp4WebSocketStream stream,
        Action<DecodedVideoFrame> onVideoFrame,
        Func<bool> canAcceptVideo,
        Action<DecodedAudioFrame> onAudioFrame,
        Action<bool, bool> onMediaInfo,
        Action<string> onAudioError,
        Action<string> onError)
    {
        _stream = stream;
        _onVideoFrame = onVideoFrame;
        _canAcceptVideo = canAcceptVideo;
        _onAudioFrame = onAudioFrame;
        _onMediaInfo = onMediaInfo;
        _onAudioError = onAudioError;
        _onError = onError;
    }

    public bool HasVideo => _videoIndex >= 0;
    public bool HasAudio => _audioIndex >= 0;

    public void Start()
    {
        if (_disposed)
        {
            return;
        }

        FfmpegBootstrap.EnsureInitialized();
        _cts = new CancellationTokenSource();
        _task = Task.Run(() => RunAsync(_cts.Token));
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _cts?.Cancel();
        _stream.Dispose();
    }

    private void RunAsync(CancellationToken ct)
    {
        try
        {
            _stream.Connect();
            OpenInput();

            bool catchingUp = false;

            while (!ct.IsCancellationRequested)
            {
                if (!catchingUp && _videoIndex >= 0 &&
                    _stream.QueuedMessages > CatchUpMessages)
                {
                    catchingUp = true;
                }

                int result = ffmpeg.av_read_frame(_format, _packet);
                if (result < 0)
                {
                    if (result == ffmpeg.AVERROR_EOF)
                    {
                        break;
                    }

                    if (result == ffmpeg.AVERROR(ffmpeg.EAGAIN))
                    {
                        continue;
                    }

                    throw new InvalidOperationException(ErrorText(result));
                }

                if (catchingUp)
                {
                    bool isVideoKey = _packet->stream_index == _videoIndex &&
                                      (_packet->flags & ffmpeg.AV_PKT_FLAG_KEY) != 0;

                    if (!isVideoKey)
                    {
                        ffmpeg.av_packet_unref(_packet);
                        continue;
                    }

                    catchingUp = false;
                    ffmpeg.avcodec_flush_buffers(_video);
                    if (_audio != null)
                    {
                        ffmpeg.avcodec_flush_buffers(_audio);
                    }

                    _lastPts = double.NegativeInfinity;
                    _audioLastPts = double.NegativeInfinity;
                }

                if (_packet->stream_index == _videoIndex)
                {
                    DecodeVideoPacket();
                }
                else if (_packet->stream_index == _audioIndex)
                {
                    DecodeAudioPacket();
                }

                ffmpeg.av_packet_unref(_packet);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            if (!ct.IsCancellationRequested)
            {
                _onError(exception.Message);
            }
        }
        finally
        {
            Cleanup();
        }
    }

    private void OpenInput()
    {
        _avio = new AvioContextRead(_stream);
        _format = ffmpeg.avformat_alloc_context();
        if (_format == null)
        {
            throw new InvalidOperationException("Failed to allocate AVFormatContext");
        }

        _format->pb = _avio.AvioContext;
        _format->flags |= ffmpeg.AVFMT_FLAG_DISCARD_CORRUPT;
        _format->flags |= ffmpeg.AVFMT_FLAG_CUSTOM_IO;

        AVFormatContext* format = _format;
        int result = ffmpeg.avformat_open_input(&format, null, null, null);
        _format = format;
        if (result < 0)
        {
            throw new InvalidOperationException(ErrorText(result));
        }

        result = ffmpeg.avformat_find_stream_info(_format, null);
        if (result < 0)
        {
            throw new InvalidOperationException(ErrorText(result));
        }

        bool hasVideo = TryOpenVideo();
        bool hasAudio = TryOpenAudio();

        if (!hasVideo && !hasAudio)
        {
            throw new InvalidOperationException("No playable stream in fMP4");
        }

        _packet = ffmpeg.av_packet_alloc();
        if (_packet == null)
        {
            throw new InvalidOperationException("Failed to allocate packet");
        }

        _onMediaInfo(hasVideo, hasAudio);
    }

    private bool TryOpenVideo()
    {
        int index = ffmpeg.av_find_best_stream(
            _format, AVMediaType.AVMEDIA_TYPE_VIDEO, -1, -1, null, 0);
        if (index < 0)
        {
            return false;
        }

        AVCodecParameters* parameters = _format->streams[index]->codecpar;
        AVCodec* codec = ffmpeg.avcodec_find_decoder(parameters->codec_id);
        if (codec == null)
        {
            return false;
        }

        AVCodecContext* context = ffmpeg.avcodec_alloc_context3(codec);
        if (context == null)
        {
            return false;
        }

        int result = ffmpeg.avcodec_parameters_to_context(context, parameters);
        if (result < 0)
        {
            AVCodecContext* failed = context;
            ffmpeg.avcodec_free_context(&failed);
            return false;
        }

        context->pkt_timebase = _format->streams[index]->time_base;
        context->thread_count = Math.Clamp(Environment.ProcessorCount, 1, 8);
        context->thread_type = ffmpeg.FF_THREAD_FRAME | ffmpeg.FF_THREAD_SLICE;

        result = ffmpeg.avcodec_open2(context, codec, null);
        if (result < 0)
        {
            AVCodecContext* failed = context;
            ffmpeg.avcodec_free_context(&failed);
            return false;
        }

        _frame = ffmpeg.av_frame_alloc();
        if (_frame == null)
        {
            AVCodecContext* failed = context;
            ffmpeg.avcodec_free_context(&failed);
            return false;
        }

        _video = context;
        _videoIndex = index;
        _videoTimeBase = _format->streams[index]->time_base;
        _lastPts = double.NegativeInfinity;

        AVRational frameRate = _format->streams[index]->avg_frame_rate;
        if (frameRate.num <= 0 || frameRate.den <= 0)
        {
            frameRate = _format->streams[index]->r_frame_rate;
        }

        if (frameRate.num > 0 && frameRate.den > 0)
        {
            _frameDuration = frameRate.den / (double)frameRate.num;
        }

        return true;
    }

    private bool TryOpenAudio()
    {
        int index = ffmpeg.av_find_best_stream(
            _format, AVMediaType.AVMEDIA_TYPE_AUDIO, -1, -1, null, 0);
        if (index < 0)
        {
            return false;
        }

        AVCodecParameters* parameters = _format->streams[index]->codecpar;
        AVCodec* codec = ffmpeg.avcodec_find_decoder(parameters->codec_id);
        if (codec == null)
        {
            return false;
        }

        AVCodecContext* context = ffmpeg.avcodec_alloc_context3(codec);
        if (context == null)
        {
            return false;
        }

        context->pkt_timebase = _format->streams[index]->time_base;

        int result = ffmpeg.avcodec_parameters_to_context(context, parameters);
        if (result < 0)
        {
            AVCodecContext* failed = context;
            ffmpeg.avcodec_free_context(&failed);
            return false;
        }

        result = ffmpeg.avcodec_open2(context, codec, null);
        if (result < 0)
        {
            AVCodecContext* failed = context;
            ffmpeg.avcodec_free_context(&failed);
            return false;
        }

        _audioFrame = ffmpeg.av_frame_alloc();
        if (_audioFrame == null)
        {
            AVCodecContext* failed = context;
            ffmpeg.avcodec_free_context(&failed);
            return false;
        }

        _audio = context;
        _audioIndex = index;
        _audioTimeBase = _format->streams[index]->time_base;
        _audioLastPts = double.NegativeInfinity;

        return true;
    }

    private void DecodeVideoPacket()
    {
        int result = ffmpeg.avcodec_send_packet(_video, _packet);
        if (result < 0 && result != ffmpeg.AVERROR(ffmpeg.EAGAIN))
        {
            return;
        }

        while ((result = ffmpeg.avcodec_receive_frame(_video, _frame)) >= 0)
        {
            HandleVideoFrame();
            ffmpeg.av_frame_unref(_frame);
        }
    }

    private void DecodeAudioPacket()
    {
        if (_audioFailed)
        {
            return;
        }

        try
        {
            int result = ffmpeg.avcodec_send_packet(_audio, _packet);
            if (result < 0 && result != ffmpeg.AVERROR(ffmpeg.EAGAIN))
            {
                return;
            }

            while ((result = ffmpeg.avcodec_receive_frame(_audio, _audioFrame)) >= 0)
            {
                DecodedAudioFrame? frame = ConvertAudioFrame();
                if (frame is not null)
                {
                    try
                    {
                        _onAudioFrame(frame);
                    }
                    catch
                    {
                        frame.Dispose();
                        throw;
                    }
                }

                ffmpeg.av_frame_unref(_audioFrame);
            }
        }
        catch (Exception exception)
        {
            _audioFailed = true;
            _onAudioError(exception.Message);
        }
    }

    private void HandleVideoFrame()
    {
        var width = _frame->width;
        var height = _frame->height;
        if (width <= 0 || height <= 0 || !_canAcceptVideo())
        {
            return;
        }

        var format = (AVPixelFormat)_frame->format;
        if (_sws == null || width != _swsWidth || height != _swsHeight || format != _swsFormat)
        {
            if (_sws != null)
            {
                ffmpeg.sws_freeContext(_sws);
            }

            _sws = ffmpeg.sws_getContext(
                width,
                height,
                format,
                width,
                height,
                AVPixelFormat.AV_PIX_FMT_BGRA,
                ffmpeg.SWS_POINT,
                null,
                null,
                null);

            _swsWidth = width;
            _swsHeight = height;
            _swsFormat = format;

            if (_sws == null)
            {
                return;
            }
        }

        var pts = ReadVideoPts();
        byte[] pixels = ArrayPool<byte>.Shared.Rent(width * height * 4);
        var frame = new DecodedVideoFrame(pixels, width, height, pts);

        try
        {
            fixed (byte* destination = pixels)
            {
                byte*[] destinationData = new byte*[] { destination, null, null, null };
                int[] destinationLines = new[] { width * 4, 0, 0, 0 };

                ffmpeg.sws_scale(
                    _sws,
                    _frame->data,
                    _frame->linesize,
                    0,
                    height,
                    destinationData,
                    destinationLines);
            }

            _onVideoFrame(frame);
        }
        catch
        {
            frame.Dispose();
            throw;
        }
    }

    private DecodedAudioFrame? ConvertAudioFrame()
    {
        int inputRate = _audioFrame->sample_rate;
        int inputChannels = _audioFrame->ch_layout.nb_channels;
        var inputFormat = (AVSampleFormat)_audioFrame->format;

        if (inputRate <= 0)
        {
            inputRate = _audio->sample_rate;
        }

        if (inputChannels <= 0)
        {
            inputChannels = _audio->ch_layout.nb_channels;
        }

        if (inputRate <= 0 || inputChannels <= 0)
        {
            return null;
        }

        EnsureResampler(inputFormat, inputRate, inputChannels);

        long delay = ffmpeg.swr_get_delay(_swr, inputRate);
        int outputSamples = (int)ffmpeg.av_rescale_rnd(
            delay + _audioFrame->nb_samples,
            AudioOutputRate,
            inputRate,
            AVRounding.AV_ROUND_UP);

        if (outputSamples <= 0)
        {
            return null;
        }

        int capacity = outputSamples * AudioOutputChannels * AudioBytesPerSample;
        byte[] pcm = ArrayPool<byte>.Shared.Rent(capacity);
        int converted;

        fixed (byte* destination = pcm)
        {
            byte** destinationPlanes = stackalloc byte*[1];
            destinationPlanes[0] = destination;

            byte** sourcePlanes = stackalloc byte*[AudioPlaneCount];
            for (uint i = 0; i < AudioPlaneCount; i++)
            {
                sourcePlanes[i] = _audioFrame->data[i];
            }

            converted = ffmpeg.swr_convert(
                _swr,
                destinationPlanes,
                outputSamples,
                sourcePlanes,
                _audioFrame->nb_samples);
        }

        if (converted < 0)
        {
            ArrayPool<byte>.Shared.Return(pcm);
            throw new InvalidOperationException(ErrorText(converted));
        }

        int length = converted * AudioOutputChannels * AudioBytesPerSample;
        if (length <= 0)
        {
            ArrayPool<byte>.Shared.Return(pcm);
            return null;
        }

        double duration = converted / (double)AudioOutputRate;
        double pts = ReadAudioPts(duration);
        return new DecodedAudioFrame(pcm, length, pts, duration);
    }

    private void EnsureResampler(
        AVSampleFormat inputFormat,
        int inputRate,
        int inputChannels)
    {
        if (_swr != null &&
            inputFormat == _swrInputFormat &&
            inputRate == _swrInputRate &&
            inputChannels == _swrInputChannels)
        {
            return;
        }

        DisposeResampler();

        _swr = ffmpeg.swr_alloc();
        if (_swr == null)
        {
            throw new InvalidOperationException("Failed to allocate resampler");
        }

        AVChannelLayout inputLayout;
        ffmpeg.av_channel_layout_default(&inputLayout, inputChannels);

        AVChannelLayout outputLayout;
        ffmpeg.av_channel_layout_default(&outputLayout, AudioOutputChannels);

        ffmpeg.av_opt_set_chlayout(_swr, "in_chlayout", &inputLayout, 0);
        ffmpeg.av_opt_set_chlayout(_swr, "out_chlayout", &outputLayout, 0);
        ffmpeg.av_opt_set_int(_swr, "in_sample_rate", inputRate, 0);
        ffmpeg.av_opt_set_int(_swr, "out_sample_rate", AudioOutputRate, 0);
        ffmpeg.av_opt_set_sample_fmt(_swr, "in_sample_fmt", inputFormat, 0);
        ffmpeg.av_opt_set_sample_fmt(
            _swr, "out_sample_fmt", AVSampleFormat.AV_SAMPLE_FMT_S16, 0);

        int result = ffmpeg.swr_init(_swr);
        if (result < 0)
        {
            DisposeResampler();
            throw new InvalidOperationException(ErrorText(result));
        }

        _swrInputFormat = inputFormat;
        _swrInputRate = inputRate;
        _swrInputChannels = inputChannels;
    }

    private void DisposeResampler()
    {
        if (_swr != null)
        {
            SwrContext* swr = _swr;
            ffmpeg.swr_free(&swr);
            _swr = null;
        }

        _swrInputFormat = AVSampleFormat.AV_SAMPLE_FMT_NONE;
        _swrInputRate = 0;
        _swrInputChannels = 0;
    }

    private double ReadVideoPts()
    {
        long timestamp = _frame->best_effort_timestamp;
        if (timestamp == ffmpeg.AV_NOPTS_VALUE)
        {
            timestamp = _frame->pts;
        }

        if (timestamp == ffmpeg.AV_NOPTS_VALUE)
        {
            _lastPts = double.IsNegativeInfinity(_lastPts) ? 0 : _lastPts + _frameDuration;
            return _lastPts;
        }

        double timeBase = _videoTimeBase.den == 0
            ? 0.001
            : _videoTimeBase.num / (double)_videoTimeBase.den;
        _lastPts = timestamp * timeBase;
        return _lastPts;
    }

    private double ReadAudioPts(double duration)
    {
        long timestamp = _audioFrame->best_effort_timestamp;
        if (timestamp == ffmpeg.AV_NOPTS_VALUE)
        {
            timestamp = _audioFrame->pts;
        }

        if (timestamp == ffmpeg.AV_NOPTS_VALUE)
        {
            double fallback = double.IsNegativeInfinity(_audioLastPts)
                ? 0
                : _audioLastPts;
            _audioLastPts = fallback + duration;
            return fallback;
        }

        double timeBase = _audioTimeBase.den == 0
            ? 0.001
            : _audioTimeBase.num / (double)_audioTimeBase.den;
        double pts = timestamp * timeBase;
        _audioLastPts = pts + duration;
        return pts;
    }

    private void Cleanup()
    {
        DisposeResampler();

        if (_audioFrame != null)
        {
            AVFrame* audioFrame = _audioFrame;
            ffmpeg.av_frame_free(&audioFrame);
            _audioFrame = null;
        }

        if (_audio != null)
        {
            AVCodecContext* audio = _audio;
            ffmpeg.avcodec_free_context(&audio);
            _audio = null;
        }

        if (_sws != null)
        {
            ffmpeg.sws_freeContext(_sws);
            _sws = null;
        }

        if (_video != null)
        {
            AVCodecContext* video = _video;
            ffmpeg.avcodec_free_context(&video);
            _video = null;
        }

        if (_packet != null)
        {
            AVPacket* packet = _packet;
            ffmpeg.av_packet_free(&packet);
            _packet = null;
        }

        if (_frame != null)
        {
            AVFrame* frame = _frame;
            ffmpeg.av_frame_free(&frame);
            _frame = null;
        }

        if (_format != null)
        {
            AVFormatContext* format = _format;
            ffmpeg.avformat_close_input(&format);
            _format = null;
        }

        _avio?.Dispose();
        _avio = null;
    }

    private static string ErrorText(int code)
    {
        var buffer = stackalloc byte[256];
        ffmpeg.av_strerror(code, buffer, 256);
        return Marshal.PtrToStringUTF8((IntPtr)buffer) ?? $"FFmpeg error {code}";
    }
}
