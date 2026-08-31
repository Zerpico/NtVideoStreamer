using FFmpeg.AutoGen;
using Microsoft.Extensions.Logging;
using NtStreamer.Codec.Demuxer.FFmpegUtils;
using NtStreamer.Codec.Demuxer.Helpers;
using NtStreamer.Codec.Hardware;
using NtStreamer.Codec.Transcoder.Models;
using NtStreamer.Codec.Types;
using System.Runtime.InteropServices;

namespace NtStreamer.Codec.Transcoder.Encoder;

/// <summary>
/// Opens a video encoder on the device chosen by the <see cref="HardwareAccelerationSelector"/>.
/// <para>
/// The critical optimization lives here: when the encoder ends up on the same device as the decoder, the decoder's
/// hardware frames pool is reused (<c>av_buffer_ref</c>) instead of allocating a second one. That keeps decoded
/// frames on the GPU all the way through to the encoder with zero copies. When the requested device cannot encode
/// the target codec it falls back to software (the hybrid path), and <see cref="VideoEncoder"/> downloads frames
/// from the GPU as needed.
/// </para>
/// </summary>
internal static unsafe class EncoderFactory
{
    public static AvCodecContextWrapper CreateVideoEncoderContext(
        ILoggerFactory loggerFactory,
        EncoderParameter encoderParameters,
        BufferRefWrapper? decoderHwFramesCtx,
        out AvCodecParametersWrapper? codecParameters,
        out BufferRefWrapper? encoderHwFramesCtx)
    {
        var logger = loggerFactory.CreateLogger("VideoEncoder");
        codecParameters = null;
        encoderHwFramesCtx = null;

        var attempts = encoderParameters.DeviceType == AVHWDeviceType.AV_HWDEVICE_TYPE_NONE
            ? [AVHWDeviceType.AV_HWDEVICE_TYPE_NONE]
            : new[] { encoderParameters.DeviceType, AVHWDeviceType.AV_HWDEVICE_TYPE_NONE };

        foreach (var deviceType in attempts)
        {
            BufferRefWrapper? hwDeviceCtx = null;
            BufferRefWrapper? hwFramesCtx = null;
            AVCodecContext* codecContext;
            AVCodec* selectedEncoder;
            var hwPixelFormat = AVPixelFormat.AV_PIX_FMT_NONE;

            if (deviceType != AVHWDeviceType.AV_HWDEVICE_TYPE_NONE)
            {
                try
                {
                    hwDeviceCtx = HardwareDeviceManager.GetOrCreateDeviceContext(deviceType);
                }
                catch
                {
                    continue;
                }

                var hwEncoder = FindEncoderWithHardwareSupport(encoderParameters.CodecId, deviceType);
                if (hwEncoder == null)
                    continue;

                var hwFormat = FindSupportedPixelFormat(hwEncoder, deviceType);
                if (hwFormat == AVPixelFormat.AV_PIX_FMT_NONE)
                    continue;

                selectedEncoder = hwEncoder;
                hwPixelFormat = hwFormat;
                codecContext = ffmpeg.avcodec_alloc_context3(selectedEncoder);
                if (codecContext == null)
                    continue;

                // Same device as the decoder -> reuse its pool (no cross-device copy). Otherwise allocate our own.
                if (decoderHwFramesCtx != null)
                {
                    var decHwCtx = (AVHWFramesContext*)decoderHwFramesCtx.Pointer->data;
                    hwFramesCtx = decHwCtx->device_ctx == hwDeviceCtx.Pointer->data
                        ? new BufferRefWrapper(ffmpeg.av_buffer_ref(decoderHwFramesCtx.Pointer))
                        : CreateHardwareFramesContext(hwDeviceCtx, selectedEncoder, encoderParameters.FrameParameter, hwFormat);
                }
                else
                {
                    hwFramesCtx = CreateHardwareFramesContext(hwDeviceCtx, selectedEncoder, encoderParameters.FrameParameter, hwFormat);
                }

                if (hwFramesCtx == null)
                {
                    ffmpeg.avcodec_free_context(&codecContext);
                    continue;
                }
            }
            else
            {
                logger.LogInformation("Using software video encoder for {Codec}", encoderParameters.CodecId);
                selectedEncoder = ffmpeg.avcodec_find_encoder(encoderParameters.CodecId);
                if (selectedEncoder == null)
                    throw new InvalidOperationException($"Cannot find encoder for codec {encoderParameters.CodecId}");

                codecContext = ffmpeg.avcodec_alloc_context3(selectedEncoder);
            }

            var wrapper = CreateEncoder(logger, encoderParameters, codecContext, selectedEncoder, hwDeviceCtx, hwFramesCtx, hwPixelFormat, deviceType);
            if (wrapper == null)
            {
                if (hwFramesCtx != null && (decoderHwFramesCtx == null || hwFramesCtx.Pointer != decoderHwFramesCtx.Pointer))
                    hwFramesCtx.Dispose();
                continue;
            }

            encoderHwFramesCtx = hwFramesCtx;

            var param = ffmpeg.avcodec_parameters_alloc();
            ffmpeg.avcodec_parameters_from_context(param, wrapper);
            codecParameters = new AvCodecParametersWrapper(param);
            return wrapper;
        }

        throw new FFmpegException("Failed to open video encoder");
    }

    private static AvCodecContextWrapper? CreateEncoder(
        ILogger logger,
        EncoderParameter encoderParameters,
        AVCodecContext* codecContext,
        AVCodec* selectedEncoder,
        BufferRefWrapper? hwDeviceCtx,
        BufferRefWrapper? hwFramesCtx,
        AVPixelFormat hwPixelFormat,
        AVHWDeviceType deviceType)
    {
        var encoderName = Marshal.PtrToStringUTF8((nint)selectedEncoder->name) ?? string.Empty;
        var deviceName = deviceType == AVHWDeviceType.AV_HWDEVICE_TYPE_NONE ? "software" : ffmpeg.av_hwdevice_get_type_name(deviceType);
        logger.LogInformation("[{Encoder}] Using video encoder: {Device}", encoderName, deviceName);

        codecContext->width = encoderParameters.FrameParameter.Width;
        codecContext->height = encoderParameters.FrameParameter.Height;

        // 100 chosen because the frame rate is rounded to two decimal places.
        codecContext->time_base = new AVRational { num = 100, den = (int)(encoderParameters.Fps * 100) };
        codecContext->framerate = new AVRational { num = (int)(encoderParameters.Fps * 1000), den = 1000 };

        if (encoderParameters.Bitrate is { } bitrate and > 0)
            codecContext->bit_rate = bitrate;

        var codecId = selectedEncoder->id;
        var isAvcFamily = codecId is AVCodecID.AV_CODEC_ID_H264 or AVCodecID.AV_CODEC_ID_HEVC or AVCodecID.AV_CODEC_ID_VVC;

        if (isAvcFamily)
        {
            codecContext->gop_size = (int)(encoderParameters.Fps * 2);
            codecContext->thread_count = Math.Max(1, Environment.ProcessorCount / 4);
            codecContext->max_b_frames = 0;

            // NOTE: deliberately NOT setting AV_CODEC_FLAG_GLOBAL_HEADER. We want SPS/PPS emitted inband with every
            // key frame so that downstream tracks (MediaChannel.TryUpdateFromAccessUnit) pick up the new parameter
            // sets and resolution automatically for live/RTP delivery.
        }

        if (hwFramesCtx != null && hwPixelFormat != AVPixelFormat.AV_PIX_FMT_NONE)
        {
            codecContext->hw_frames_ctx = ffmpeg.av_buffer_ref(hwFramesCtx.Pointer);
            codecContext->pix_fmt = hwPixelFormat;
        }
        else
        {
            codecContext->pix_fmt = encoderParameters.FrameParameter.Format;
        }

        if (hwDeviceCtx != null)
            codecContext->hw_device_ctx = ffmpeg.av_buffer_ref(hwDeviceCtx.Pointer);


        var encOpts = GetEncoderOptions(codecId);

        if (encoderName.EndsWith("_amf"))
        {
            encOpts["profile"] = "main";
            encOpts["preset"] = "speed";
            encOpts["quality"] = "speed";
            encOpts["rc"] = "4";
        }

        if (hwDeviceCtx != null)
        {
            encOpts["profile"] = "main";
            encOpts.Remove("tune");
        }

        if (encoderName.EndsWith("_qsv"))
        {
            encOpts["async_depth"] = "4";
            encOpts["profile"] = "baseline";
            encOpts["preset"] = "veryfast";
            codecContext->max_b_frames = 0;
            codecContext->global_quality = 23;
        }

        if (codecId != AVCodecID.AV_CODEC_ID_H264 && encOpts.TryGetValue("profile", out var profile) && profile == "baseline")
            encOpts["profile"] = "main";

        if (!isAvcFamily)
        {
            encOpts["rc_mode"] = "VBR";
            encOpts.Remove("profile");
            encOpts.Remove("preset");
            encOpts.Remove("tune");
            codecContext->global_quality = 23;
        }

        AVDictionary* opts = null;
        foreach (var opt in encOpts)
            ffmpeg.av_dict_set(&opts, opt.Key, opt.Value, 0);

        var ret = ffmpeg.avcodec_open2(codecContext, selectedEncoder, &opts);
        ffmpeg.av_dict_free(&opts);

        if (ret < 0)
        {
            logger.LogWarning("Failed to open video encoder: {Error}", StringConverter.DecodeMessage(ret));
            ffmpeg.avcodec_free_context(&codecContext);
            return null;
        }

        Extensions.LogHwFramesContext(logger, LogLevel.Debug, "Encoder", codecContext->hw_frames_ctx);
        return new AvCodecContextWrapper(codecContext);
    }

    private static AVCodec* FindEncoderWithHardwareSupport(AVCodecID codecId, AVHWDeviceType deviceType)
    {
        void* opaque = null;
        for (var codec = ffmpeg.av_codec_iterate(&opaque); codec != null; codec = ffmpeg.av_codec_iterate(&opaque))
        {
            if (ffmpeg.av_codec_is_encoder(codec) == 0 || codec->id != codecId)
                continue;

            for (var i = 0; ; i++)
            {
                var config = ffmpeg.avcodec_get_hw_config(codec, i);
                if (config == null)
                    break;

                if (config->device_type == deviceType && (config->methods & 0x01) != 0)
                    return codec;
            }
        }

        return null;
    }

    private static AVPixelFormat FindSupportedPixelFormat(AVCodec* encoder, AVHWDeviceType deviceType)
    {
        for (var i = 0; ; i++)
        {
            var config = ffmpeg.avcodec_get_hw_config(encoder, i);
            if (config == null)
                break;

            if (config->device_type == deviceType)
                return config->pix_fmt;
        }

        return AVPixelFormat.AV_PIX_FMT_NONE;
    }

    private static BufferRefWrapper? CreateHardwareFramesContext(
        BufferRefWrapper deviceCtx,
        AVCodec* codec,
        FrameParameter frameParameter,
        AVPixelFormat hwFormat)
    {
        var framesRef = ffmpeg.av_hwframe_ctx_alloc(deviceCtx.Pointer);
        if (framesRef == null)
            return null;

        var framesCtx = (AVHWFramesContext*)framesRef->data;
        framesCtx->format = hwFormat;
        framesCtx->sw_format = Extensions.FixLegacyFormat(frameParameter.Format);
        framesCtx->width = frameParameter.Width;
        framesCtx->height = frameParameter.Height;
        framesCtx->initial_pool_size = hwFormat == AVPixelFormat.AV_PIX_FMT_QSV ? 16 : 4;

        if (codec->pix_fmts != null)
            framesCtx->sw_format = ffmpeg.avcodec_find_best_pix_fmt_of_list(codec->pix_fmts, framesCtx->sw_format, 0, null);

        if (ffmpeg.av_hwframe_ctx_init(framesRef) >= 0)
            return new BufferRefWrapper(framesRef);

        ffmpeg.av_buffer_unref(&framesRef);
        return null;
    }

    private static Dictionary<string, string> GetEncoderOptions(AVCodecID codecId)
    {
        return codecId switch
        {
            AVCodecID.AV_CODEC_ID_H264 => new Dictionary<string, string>
            {
                ["profile"] = "baseline",
                ["preset"] = "fast",
                ["tune"] = "zerolatency"
            },

            AVCodecID.AV_CODEC_ID_HEVC => new Dictionary<string, string>
            {
                ["profile"] = "main",
                ["preset"] = "fast",
                ["tune"] = "zerolatency"
            },

            AVCodecID.AV_CODEC_ID_VVC => new Dictionary<string, string>
            {
                ["preset"] = "fast"
            },

            AVCodecID.AV_CODEC_ID_VP8 or AVCodecID.AV_CODEC_ID_VP9 => new Dictionary<string, string>
            {
                ["deadline"] = "realtime",
                ["cpu-used"] = "5"
            },

            AVCodecID.AV_CODEC_ID_MPEG2VIDEO => new Dictionary<string, string>
            {
                ["profile"] = "main"
            },
            AVCodecID.AV_CODEC_ID_MJPEG => new Dictionary<string, string>
            {
                ["huffman"] = "0"
            },

            AVCodecID.AV_CODEC_ID_MPEG4 => new Dictionary<string, string>(),

            _ => new Dictionary<string, string>()
        };
    }
}
