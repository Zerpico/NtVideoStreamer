using FFmpeg.AutoGen;
using Microsoft.Extensions.Logging;
using NtStreamer.Codec.Demuxer.FFmpegUtils;
using NtStreamer.Codec.Transcoder.Hardware;
using NtStreamer.Codec.Transcoder.Models;
using NtStreamer.Codec.Transcoder.Types;
using NtStreamer.Codec.Transcoder.Utils;

namespace NtStreamer.Codec.Transcoder.Decoder;

/// <summary>
/// Opens a video decoder on the device chosen by the <see cref="HardwareAccelerationSelector"/>.
/// Unlike a self-selecting factory, this one is told exactly which device to use so the whole chain
/// (decode -> filter -> encode) stays on a single device; it only falls back to software if the requested
/// hardware device fails to open.
/// </summary>
public static unsafe class DecoderFactory
{
    /// <param name="preallocateHwFrames">
    /// Whether to allocate the frames pool up front. At stream start the geometry is known and owning the pool is
    /// preferable; on a mid-stream re-init the new resolution is unknown, so we let the decoder allocate the pool
    /// itself after parsing the bitstream.
    /// </param>
    public static AvCodecContextWrapper CreateVideoDecoderContext(
        ILoggerFactory loggerFactory,
        DecoderParameter parameters,
        out FrameParameter outFrameParameters,
        out BufferRefWrapper? hwFramesCtx,
        bool preallocateHwFrames = true)
    {
        var logger = loggerFactory.CreateLogger("VideoDecoder");
        hwFramesCtx = null;

        // Preferred device first, software as the guaranteed fallback.
        var attempts = parameters.DeviceType == AVHWDeviceType.AV_HWDEVICE_TYPE_NONE
            ? [AVHWDeviceType.AV_HWDEVICE_TYPE_NONE]
            : new[] { parameters.DeviceType, AVHWDeviceType.AV_HWDEVICE_TYPE_NONE };

        foreach (var deviceType in attempts)
        {
            AVCodec* selectedDecoder;
            AVCodecContext* codecContext;
            BufferRefWrapper? hwDeviceCtx = null;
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

                var hwDecoder = FindDecoderWithHardwareSupport(parameters.CodecId, deviceType);
                if (hwDecoder == null)
                    continue;

                var hwFormat = FindSupportedPixelFormat(hwDecoder, deviceType);
                if (hwFormat == AVPixelFormat.AV_PIX_FMT_NONE)
                    continue;

                selectedDecoder = hwDecoder;
                hwPixelFormat = hwFormat;
                codecContext = ffmpeg.avcodec_alloc_context3(selectedDecoder);

                if (preallocateHwFrames)
                {
                    hwFramesCtx = CreateHardwareFramesContext(hwDeviceCtx, parameters.FrameParameter, hwFormat);
                    if (hwFramesCtx == null)
                    {
                        ffmpeg.avcodec_free_context(&codecContext);
                        continue;
                    }
                }
            }
            else
            {
                selectedDecoder = ffmpeg.avcodec_find_decoder(parameters.CodecId);
                if (selectedDecoder == null)
                    throw new InvalidOperationException($"Cannot find decoder for codec {parameters.CodecId}");

                codecContext = ffmpeg.avcodec_alloc_context3(selectedDecoder);
            }

            var wrapper = CreateDecoder(logger, parameters, codecContext, selectedDecoder, hwDeviceCtx, hwFramesCtx, hwPixelFormat, deviceType);
            if (wrapper == null)
            {
                hwFramesCtx?.Dispose();
                hwFramesCtx = null;
                continue;
            }

            outFrameParameters = new FrameParameter(wrapper.Width, wrapper.Height, wrapper.PixelFormat);
            return wrapper;
        }

        throw new FFmpegException("Failed to open video decoder");
    }

    private static AvCodecContextWrapper? CreateDecoder(
        ILogger logger,
        DecoderParameter parameters,
        AVCodecContext* codecContext,
        AVCodec* selectedDecoder,
        BufferRefWrapper? hwDeviceCtx,
        BufferRefWrapper? hwFramesCtx,
        AVPixelFormat hwPixelFormat,
        AVHWDeviceType deviceType)
    {
        var decoderName = deviceType == AVHWDeviceType.AV_HWDEVICE_TYPE_NONE
            ? "software"
            : ffmpeg.av_hwdevice_get_type_name(deviceType);
        logger.LogInformation("Opening video decoder for {Codec}: {Decoder}", parameters.CodecId, decoderName);

        codecContext->width = parameters.FrameParameter.Width;
        codecContext->height = parameters.FrameParameter.Height;
        codecContext->codec_id = parameters.CodecId;

        // Packets carry PTS in TimeSpan ticks (10,000,000 per second). Declaring the same packet time base lets the
        // decoder compute a correct best_effort_timestamp in those units, which the encoder later rescales.
        codecContext->pkt_timebase = new AVRational { num = 1, den = (int)TimeSpan.TicksPerSecond };

        if (hwFramesCtx != null)
        {
            codecContext->hw_frames_ctx = ffmpeg.av_buffer_ref(hwFramesCtx.Pointer);
            codecContext->pix_fmt = hwPixelFormat;
        }
        else if (deviceType != AVHWDeviceType.AV_HWDEVICE_TYPE_NONE)
        {
            // The HW decoder allocates its own surface pool; ask it for the hardware format.
            codecContext->pix_fmt = hwPixelFormat;

            // A small surplus of surfaces in the decoder pool (shared decode->encode). Kept small on purpose:
            // QSV on D3D11 allocates the pool as one texture array and an oversized value fails with E_OUTOFMEMORY.
            codecContext->extra_hw_frames = 8;
        }
        else
        {
            codecContext->pix_fmt = parameters.FrameParameter.Format;
        }

        if (hwDeviceCtx != null)
            codecContext->hw_device_ctx = ffmpeg.av_buffer_ref(hwDeviceCtx.Pointer);

        var ret = ffmpeg.avcodec_open2(codecContext, selectedDecoder, null);
        if (ret < 0)
        {
            hwFramesCtx?.Dispose();
            ffmpeg.avcodec_free_context(&codecContext);
            return null;
        }

        TranscoderUtils.LogHwFramesContext(logger, LogLevel.Debug, "Decoder", codecContext->hw_frames_ctx);
        return new AvCodecContextWrapper(codecContext);
    }

    private static AVCodec* FindDecoderWithHardwareSupport(AVCodecID codecId, AVHWDeviceType deviceType)
    {
        void* opaque = null;
        for (var codec = ffmpeg.av_codec_iterate(&opaque); codec != null; codec = ffmpeg.av_codec_iterate(&opaque))
        {
            if (ffmpeg.av_codec_is_decoder(codec) == 0 || codec->id != codecId)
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

    private static AVPixelFormat FindSupportedPixelFormat(AVCodec* decoder, AVHWDeviceType deviceType)
    {
        for (var i = 0; ; i++)
        {
            var config = ffmpeg.avcodec_get_hw_config(decoder, i);
            if (config == null)
                break;

            if (config->device_type == deviceType)
                return config->pix_fmt;
        }

        return AVPixelFormat.AV_PIX_FMT_NONE;
    }

    private static BufferRefWrapper? CreateHardwareFramesContext(
        BufferRefWrapper deviceCtx,
        FrameParameter frameParameter,
        AVPixelFormat hwFormat)
    {
        var framesRef = ffmpeg.av_hwframe_ctx_alloc(deviceCtx.Pointer);
        if (framesRef == null)
            return null;

        var framesCtx = (AVHWFramesContext*)framesRef->data;
        framesCtx->format = hwFormat;
        framesCtx->width = frameParameter.Width;
        framesCtx->height = frameParameter.Height;

        // QSV requires a fixed frame pool size.
        framesCtx->initial_pool_size = hwFormat == AVPixelFormat.AV_PIX_FMT_QSV ? 16 : 4;

        // Force NV12 as the software format of the pool (broadly supported by HW encoders).
        framesCtx->sw_format = AVPixelFormat.AV_PIX_FMT_NV12;

        var ret = ffmpeg.av_hwframe_ctx_init(framesRef);
        if (ret < 0)
        {
            ffmpeg.av_buffer_unref(&framesRef);
            return null;
        }

        return new BufferRefWrapper(framesRef);
    }
}
