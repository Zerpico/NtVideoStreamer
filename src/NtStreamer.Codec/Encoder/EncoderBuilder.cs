using FFmpeg.AutoGen;
using Microsoft.Extensions.Logging;
using NtStreamer.Codec.Demuxer.FFmpegUtils;
using NtStreamer.Codec.Hardware;
using NtStreamer.Codec.Models;
using NtStreamer.Core.Abstractions.Codecs;
using NtStreamer.Core.Models;

namespace NtStreamer.Codec.Encoder;

/// <summary>
/// Публичная фабрика энкодеров (DI: IEncoderBuilder). Просто собирает общие VideoEncoder /
/// AudioEncoder (IVideoEncoder / IAudioEncoder, контексты открывает EncoderFactory), без per-codec логики.
/// </summary>
internal sealed class EncoderBuilder : IEncoderBuilder
{
    private readonly ILoggerFactory _loggerFactory;
    private readonly HardwareAccelerationSelector _selector;

    public EncoderBuilder(ILoggerFactory loggerFactory)
    {
        _loggerFactory = loggerFactory;
        // Общий на процесс кеш возможностей - как у транскодера (одна проба на машину).
        _selector = new HardwareAccelerationSelector(HardwareCapabilityCache.Shared, loggerFactory);
    }

    public IVideoEncoder CreateVideoEncoder(CodecType codecType, int width, int height, double fps, bool globalHeader = false,
        int? bitrate = null, int? maxBitrate = null, int? quality = null)
    {
        var encoder = new VideoEncoder(_loggerFactory);
        try
        {
            var pixelFormat = codecType == CodecType.MJPEG
                ? AVPixelFormat.AV_PIX_FMT_YUVJ420P
                : AVPixelFormat.AV_PIX_FMT_YUV420P;

            var codecId = codecType.ToAvCodecId();

            // Пробуем аппаратный энкодер, fallback на software, если устройство недоступно/не открылось
            var deviceType = _selector.SelectForEncode(codecId);

            encoder.Initialize(
                new EncoderParameter(
                    new FrameParameter(width, height, pixelFormat),
                    codecId,
                    fps,
                    deviceType,
                    new BitrateRequest(bitrate, maxBitrate, quality)),
                decoderHwFramesCtx: null);

            return encoder;
        }
        catch
        {
            encoder.Dispose();
            throw;
        }
    }

    public IAudioEncoder CreateAudioEncoder(CodecType codecType, SampleRate sampleRate, int channels, int? bitrate)
    {
        var encoder = new AudioEncoder(_loggerFactory);
        try
        {
            // Use NONE for format - let the factory pick a supported one (FLTP preferred).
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
