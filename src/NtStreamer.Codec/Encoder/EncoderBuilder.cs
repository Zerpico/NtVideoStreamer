using FFmpeg.AutoGen;
using Microsoft.Extensions.Logging;
using NtStreamer.Codec.Demuxer.FFmpegUtils;
using NtStreamer.Codec.Models;
using NtStreamer.Core.Abstractions.Codecs;
using NtStreamer.Core.Models;

namespace NtStreamer.Codec.Encoder;

/// <summary>
/// The single public encoder factory (DI: <see cref="IEncoderBuilder"/>). It just wires the shared
/// <see cref="VideoEncoder"/> / <see cref="AudioEncoder"/> (both implement <see cref="IMediaEncoder"/> and open their
/// contexts through <see cref="EncoderFactory"/>) — no per-codec logic is duplicated here.
/// </summary>
internal sealed class EncoderBuilder : IEncoderBuilder
{
    private readonly ILoggerFactory _loggerFactory;

    public EncoderBuilder(ILoggerFactory loggerFactory)
    {
        _loggerFactory = loggerFactory;
    }

    public IMediaEncoder CreateVideoEncoder(CodecType codecType, int width, int height, int fps, bool globalHeader = false)
    {
        var encoder = new VideoEncoder(_loggerFactory);
        try
        {
            var pixelFormat = codecType == CodecType.MJPEG
                ? AVPixelFormat.AV_PIX_FMT_YUVJ420P
                : AVPixelFormat.AV_PIX_FMT_YUV420P;

            encoder.Initialize(
                new EncoderParameter(
                    new FrameParameter(width, height, pixelFormat),
                    codecType.ToAvCodecId(),
                    fps,
                    AVHWDeviceType.AV_HWDEVICE_TYPE_NONE),
                decoderHwFramesCtx: null);

            return encoder;
        }
        catch
        {
            encoder.Dispose();
            throw;
        }
    }

    public IMediaEncoder CreateAudioEncoder(CodecType codecType, int sampleRate, int channels, int bitrate)
    {
        var encoder = new AudioEncoder(_loggerFactory);
        try
        {
            // Use NONE for format — let the factory pick a supported one (FLTP preferred).
            var audioParam = new AudioParameter(sampleRate, channels, AVSampleFormat.AV_SAMPLE_FMT_NONE);
            encoder.Initialize(new AudioEncoderParameter(codecType.ToAvCodecId(), audioParam, bitrate));
            return encoder;
        }
        catch
        {
            encoder.Dispose();
            throw;
        }
    }
}
