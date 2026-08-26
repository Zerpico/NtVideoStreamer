using FFmpeg.AutoGen;
using NtStreamer.Codec.Demuxer.FFmpegUtils;
using NtStreamer.Codec.Transcoder.Types;

namespace NtStreamer.Codec.Transcoder.Scaler;

/// <summary>
/// Audio format converter built on FFmpeg's <c>swr_convert</c>. Initialized once and re-initialized only when the
/// input format changes. Used to bring decoded audio into the sample format / rate / channel layout the encoder wants.
/// </summary>
public sealed unsafe class AudioResampler : IDisposable
{
    // AVFrame.data holds up to 8 planes; planar formats need a pointer per plane.
    private const int PlaneCount = 8;

    private SwrContext* _swrContext;

    private AVSampleFormat _inputFormat = AVSampleFormat.AV_SAMPLE_FMT_NONE;
    private int _inputSampleRate;
    private int _inputChannels;

    private AVSampleFormat _outputFormat = AVSampleFormat.AV_SAMPLE_FMT_NONE;
    private int _outputSampleRate;
    private int _outputChannels;

    private bool _disposed;

    public bool IsInitialized => _swrContext != null;

    public AVSampleFormat OutputFormat => _outputFormat;

    public int OutputSampleRate => _outputSampleRate;

    public int OutputChannels => _outputChannels;

    public void SetOutputFormat(AVSampleFormat format, int sampleRate, int channels)
    {
        if (_outputFormat == format && _outputSampleRate == sampleRate && _outputChannels == channels)
            return;

        DisposeContext();
        _outputFormat = format;
        _outputSampleRate = sampleRate;
        _outputChannels = channels;
    }

    public bool IsPassthrough(AVSampleFormat format, int sampleRate, int channels) =>
        format == _outputFormat && sampleRate == _outputSampleRate && channels == _outputChannels;

    /// <summary> Converts a frame into the target format. The caller disposes the returned frame. </summary>
    public MediaFrame Convert(MediaFrame inputFrame)
    {
        var inFormat = (AVSampleFormat)inputFrame.Pointer->format;
        var inSampleRate = inputFrame.Pointer->sample_rate;
        var inChannels = inputFrame.Pointer->ch_layout.nb_channels;

        EnsureConfigured(inFormat, inSampleRate, inChannels);

        var delay = ffmpeg.swr_get_delay(_swrContext, inSampleRate);
        var outSamples = (int)ffmpeg.av_rescale_rnd(
            delay + inputFrame.Pointer->nb_samples, _outputSampleRate, inSampleRate, AVRounding.AV_ROUND_UP);

        return ConvertInternal(inputFrame.Pointer, outSamples);
    }

    /// <summary> Flushes samples buffered inside swr (resampler delay). Returns null when there is nothing left. </summary>
    public MediaFrame? Flush()
    {
        if (_swrContext == null)
            return null;

        var delay = ffmpeg.swr_get_delay(_swrContext, _outputSampleRate);
        if (delay <= 0)
            return null;

        var frame = ConvertInternal(null, (int)delay);
        if (frame.Pointer->nb_samples > 0)
            return frame;

        frame.Dispose();
        return null;
    }

    private MediaFrame ConvertInternal(AVFrame* input, int outSamples)
    {
        if (_swrContext == null)
            throw new InvalidOperationException("Resampler not initialized");

        var outputFrame = MediaFrame.CreateFlushFrame();
        outputFrame.Pointer->nb_samples = Math.Max(1, outSamples);
        outputFrame.Pointer->sample_rate = _outputSampleRate;
        outputFrame.Pointer->format = (int)_outputFormat;
        ffmpeg.av_channel_layout_default(&outputFrame.Pointer->ch_layout, _outputChannels);

        ffmpeg.av_frame_get_buffer(outputFrame, 0).ThrowIfError("Failed to allocate resampler output frame");
        ffmpeg.av_frame_make_writable(outputFrame).ThrowIfError("Failed to make resampler output frame writable");

        byte** dstPlanes = stackalloc byte*[PlaneCount];
        for (uint i = 0; i < PlaneCount; i++)
            dstPlanes[i] = outputFrame.Pointer->data[i];

        int converted;
        if (input == null)
        {
            converted = ffmpeg.swr_convert(_swrContext, dstPlanes, outputFrame.Pointer->nb_samples, null, 0);
        }
        else
        {
            byte** srcPlanes = stackalloc byte*[PlaneCount];
            for (uint i = 0; i < PlaneCount; i++)
                srcPlanes[i] = input->data[i];

            converted = ffmpeg.swr_convert(_swrContext, dstPlanes, outputFrame.Pointer->nb_samples, srcPlanes, input->nb_samples);
        }

        if (converted < 0)
        {
            outputFrame.Dispose();
            converted.ThrowIfError("swr_convert failed");
        }

        outputFrame.Pointer->nb_samples = converted;
        return outputFrame;
    }

    private void EnsureConfigured(AVSampleFormat inputFormat, int inputSampleRate, int inputChannels)
    {
        if (_outputFormat == AVSampleFormat.AV_SAMPLE_FMT_NONE)
            throw new InvalidOperationException("Resampler output format is not set");

        if (_swrContext != null
            && inputFormat == _inputFormat
            && inputSampleRate == _inputSampleRate
            && inputChannels == _inputChannels)
        {
            return;
        }

        DisposeContext();

        _inputFormat = inputFormat;
        _inputSampleRate = inputSampleRate;
        _inputChannels = inputChannels;

        _swrContext = ffmpeg.swr_alloc();
        if (_swrContext == null)
            throw new InvalidOperationException("Failed to allocate resampler");

        AVChannelLayout inLayout;
        ffmpeg.av_channel_layout_default(&inLayout, inputChannels);

        AVChannelLayout outLayout;
        ffmpeg.av_channel_layout_default(&outLayout, _outputChannels);

        ffmpeg.av_opt_set_chlayout(_swrContext, "in_chlayout", &inLayout, 0);
        ffmpeg.av_opt_set_chlayout(_swrContext, "out_chlayout", &outLayout, 0);
        ffmpeg.av_opt_set_int(_swrContext, "in_sample_rate", inputSampleRate, 0);
        ffmpeg.av_opt_set_int(_swrContext, "out_sample_rate", _outputSampleRate, 0);
        ffmpeg.av_opt_set_sample_fmt(_swrContext, "in_sample_fmt", inputFormat, 0);
        ffmpeg.av_opt_set_sample_fmt(_swrContext, "out_sample_fmt", _outputFormat, 0);

        var ret = ffmpeg.swr_init(_swrContext);
        if (ret < 0)
        {
            DisposeContext();
            ret.ThrowIfError("Failed to initialize resampler");
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        DisposeContext();
    }

    private void DisposeContext()
    {
        if (_swrContext != null)
        {
            fixed (SwrContext** ptr = &_swrContext)
                ffmpeg.swr_free(ptr);
            _swrContext = null;
        }

        _inputFormat = AVSampleFormat.AV_SAMPLE_FMT_NONE;
        _inputSampleRate = 0;
        _inputChannels = 0;
    }
}
