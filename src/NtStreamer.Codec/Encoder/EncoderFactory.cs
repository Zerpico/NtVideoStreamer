using FFmpeg.AutoGen;
using Microsoft.Extensions.Logging;
using NtStreamer.Codec.Demuxer.FFmpegUtils;
using NtStreamer.Codec.Demuxer.Helpers;
using NtStreamer.Codec.Hardware;
using NtStreamer.Codec.Models;
using NtStreamer.Codec.Types;
using System.Runtime.InteropServices;

namespace NtStreamer.Codec.Encoder;

/// <summary>
/// Открывает энкодер-контексты ffmpeg (видео и аудио). Видео открывается на устройстве из
/// HardwareAccelerationSelector; если оно совпадает с декодером, переиспользуем его hw-frames
/// pool (av_buffer_ref) - кадры остаются на GPU без копий. Иначе fallback на software.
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

            var wrapper = CreateVideoEncoder(logger, encoderParameters, codecContext, selectedEncoder, hwDeviceCtx, hwFramesCtx, hwPixelFormat, deviceType, GetDecoderSwFormat(decoderHwFramesCtx));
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

    /// <summary>Открывает аудио-энкодер. Возвращает выбранный входной sample format и frame size (сэмплов на кадр).</summary>
    public static AvCodecContextWrapper CreateAudioEncoderContext(
        ILoggerFactory loggerFactory,
        AudioEncoderParameter parameters,
        out AVSampleFormat sampleFormat,
        out int frameSize)
    {
        var logger = loggerFactory.CreateLogger("AudioEncoder");

        var codecId = parameters.Codec;
        var codec = ffmpeg.avcodec_find_encoder(codecId);
        if (codec == null)
            throw new InvalidOperationException($"Audio encoder not found for codec {parameters.Codec}");

        var codecContext = ffmpeg.avcodec_alloc_context3(codec);
        if (codecContext == null)
            throw new InvalidOperationException($"Failed to allocate audio encoder context for {parameters.Codec}");

        // If the requested format is supported by the codec, use it; otherwise pick a supported one (FLTP preferred).
        var requestedFormat = parameters.AudioParameter.Format;
        sampleFormat = requestedFormat != AVSampleFormat.AV_SAMPLE_FMT_NONE && IsFormatSupported(codec, requestedFormat)
            ? requestedFormat
            : PickSampleFormat(codec);

        codecContext->sample_rate = parameters.AudioParameter.SampleRate.Hz;
        codecContext->sample_fmt = sampleFormat;
        codecContext->time_base = new AVRational { num = 1, den = parameters.AudioParameter.SampleRate.Hz };
        ffmpeg.av_channel_layout_default(&codecContext->ch_layout, Math.Max(1, parameters.AudioParameter.Channels));
        codecContext->bit_rate = parameters.Bitrate ?? 128000;

        // G.726 encodes at a bit rate that is part of the format: 2/3/4/5 bits per sample (16/24/32/40 kbit/s).
        if (codecId is AVCodecID.AV_CODEC_ID_ADPCM_G726 or AVCodecID.AV_CODEC_ID_ADPCM_G726LE)
            codecContext->bits_per_coded_sample = G726BitsPerSample(parameters.Bitrate);

        var encOpts = codec->id switch
        {
            AVCodecID.AV_CODEC_ID_AAC => new Dictionary<string, string> { ["profile"] = "aac_low" },
            AVCodecID.AV_CODEC_ID_MP3 => new Dictionary<string, string> { ["compression_level"] = "5" },
            AVCodecID.AV_CODEC_ID_OPUS => new Dictionary<string, string> { ["application"] = "audio", ["vbr"] = "on" },
            _ => new Dictionary<string, string>(),
        };

        // Produce out-of-band extradata (the exact AudioSpecificConfig for AAC / OpusHead / etc.) so the output track
        // advertises the real config in SDP instead of a synthesized one.
        codecContext->flags |= ffmpeg.AV_CODEC_FLAG_GLOBAL_HEADER;

        AVDictionary* opts = null;
        foreach (var opt in encOpts)
            ffmpeg.av_dict_set(&opts, opt.Key, opt.Value, 0);

        var ret = ffmpeg.avcodec_open2(codecContext, codec, &opts);
        ffmpeg.av_dict_free(&opts);
        if (ret < 0)
        {
            ffmpeg.avcodec_free_context(&codecContext);
            ret.ThrowIfError("Failed to open audio encoder");
        }

        // Some codecs (e.g. PCM) report frame_size 0/1 and accept any number of samples per frame -
        // frame_size == 1 means "arbitrary", so batch fixed-size 1024-sample packets regardless.
        frameSize = codecContext->frame_size > 1 ? codecContext->frame_size : 1024;

        logger.LogInformation("Audio encoder opened: {Codec} {SampleRate} Hz {Channels} ch fmt={Format} frame={FrameSize}",
            parameters.Codec, parameters.AudioParameter.SampleRate, parameters.AudioParameter.Channels, sampleFormat, frameSize);

        return new AvCodecContextWrapper(codecContext);
    }

    private static AvCodecContextWrapper? CreateVideoEncoder(
        ILogger logger,
        EncoderParameter encoderParameters,
        AVCodecContext* codecContext,
        AVCodec* selectedEncoder,
        BufferRefWrapper? hwDeviceCtx,
        BufferRefWrapper? hwFramesCtx,
        AVPixelFormat hwPixelFormat,
        AVHWDeviceType deviceType,
        AVPixelFormat? decoderSwFormat)
    {
        var encoderName = Marshal.PtrToStringUTF8((nint)selectedEncoder->name) ?? string.Empty;
        var deviceName = deviceType == AVHWDeviceType.AV_HWDEVICE_TYPE_NONE ? "software" : ffmpeg.av_hwdevice_get_type_name(deviceType);
        logger.LogInformation("[{Encoder}] Using video encoder: {Device}", encoderName, deviceName);

        codecContext->width = encoderParameters.FrameParameter.Width;
        codecContext->height = encoderParameters.FrameParameter.Height;

        // 100 chosen because the frame rate is rounded to two decimal places.
        codecContext->time_base = new AVRational { num = 100, den = (int)(encoderParameters.Fps * 100) };
        codecContext->framerate = new AVRational { num = (int)(encoderParameters.Fps * 1000), den = 1000 };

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
            var requested = encoderParameters.FrameParameter.Format;
            var preferred = decoderSwFormat;
            if (preferred is { } hint && hint != requested && ListSupportsFormat(selectedEncoder, hint))
            {
                // Open the encoder directly on the format the hardware decoder downloads to (usually NV12):
                // the hybrid path then needs no sws_scale at all.
                logger.LogInformation("Software encoder input format: {Format} (matches decoder download, no conversion)", hint);
                codecContext->pix_fmt = hint;
            }
            else
            {
                codecContext->pix_fmt = requested;
            }
        }

        // Программный mjpeg принимает YUV420P только как full-range; YUVJ* - устаревшие форматы.
        if (codecId == AVCodecID.AV_CODEC_ID_MJPEG)
            codecContext->color_range = AVColorRange.AVCOL_RANGE_JPEG;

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
        }

        if (codecId != AVCodecID.AV_CODEC_ID_H264 && encOpts.TryGetValue("profile", out var profile) && profile == "baseline")
            encOpts["profile"] = "main";

        if (!isAvcFamily)
        {
            encOpts["rc_mode"] = "VBR";
            encOpts.Remove("profile");
            encOpts.Remove("preset");
            encOpts.Remove("tune");
        }

        // Намерение о скорости применяется последним: он перекрывает хардкодные значения выше.
        ApplyRateControl(logger, encoderName, codecContext, encOpts, encoderParameters.Rate);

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

    /// <summary>
    /// CPU pixel format, в который скачивается hw-pool декодера (что даёт av_hwframe_transfer_data),
    /// или null для software-декодера. Декодеры, переинициализированные на ходу, имеют свой pool и
    /// дают null - энкодер потом поправляется через per-frame sw_format в VideoEncoder.
    /// </summary>
    private static AVPixelFormat? GetDecoderSwFormat(BufferRefWrapper? hwFramesCtx)
    {
        if (hwFramesCtx == null || hwFramesCtx.IsDisposed)
            return null;

        var framesCtx = (AVHWFramesContext*)hwFramesCtx.Pointer->data;
        return framesCtx->sw_format != AVPixelFormat.AV_PIX_FMT_NONE ? framesCtx->sw_format : null;
    }

    /// <summary>true, если кодек заявляет формат в списке поддерживаемых pixel format'ов.</summary>
    private static bool ListSupportsFormat(AVCodec* codec, AVPixelFormat format)
    {
        if (codec->pix_fmts == null)
            return true; // No list means the codec accepts any format.

        for (var i = 0; codec->pix_fmts[i] != AVPixelFormat.AV_PIX_FMT_NONE; i++)
            if (codec->pix_fmts[i] == format)
                return true;

        return false;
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

    /// <summary>G.726 bits-per-sample из битрейта: 16/24/32/40 kbit/s -> 2/3/4/5, иначе G726-32.</summary>
    private static int G726BitsPerSample(int? bitrate)
    {
        var bits = bitrate is { } bps ? bps / 8000 : 4;
        return bits is >= 2 and <= 5 ? bits : 4;
    }

    /// <summary>Выбирает поддерживаемый аудио sample format, предпочитая planar float.</summary>
    private static AVSampleFormat PickSampleFormat(AVCodec* codec)
    {
        // sample_fmts is a -1 terminated array (AV_SAMPLE_FMT_NONE == -1).
        if (codec->sample_fmts == null)
            return AVSampleFormat.AV_SAMPLE_FMT_FLTP;

        for (var i = 0; codec->sample_fmts[i] != AVSampleFormat.AV_SAMPLE_FMT_NONE; i++)
            if (codec->sample_fmts[i] == AVSampleFormat.AV_SAMPLE_FMT_FLTP)
                return AVSampleFormat.AV_SAMPLE_FMT_FLTP;

        return codec->sample_fmts[0];
    }

    /// <summary>Поддерживает ли кодек данный sample format.</summary>
    private static bool IsFormatSupported(AVCodec* codec, AVSampleFormat format)
    {
        if (codec->sample_fmts == null)
            return false;

        for (var i = 0; codec->sample_fmts[i] != AVSampleFormat.AV_SAMPLE_FMT_NONE; i++)
            if (codec->sample_fmts[i] == format)
                return true;

        return false;
    }

    /// <summary>
    /// Намерение о скорости - в поля AVCodecContext и AVOption кодировщика: по ним обёртки сами
    /// выбирают cbr/vbr/cq. Буфер = секунда потолка: копить на сложный кадр разрешено, прыгать выше - нет.
    /// </summary>
    private static void ApplyRateControl(ILogger logger, string encoderName, AVCodecContext* codecContext,
        Dictionary<string, string> encOpts, BitrateRequest? rate)
    {
        if (rate is null)
            return;

        // Качество исключает оба битрейта: так же их читает валидатор сервера и мастер клиента.
        if (rate.Quality is { } quality)
        {
            ApplyQuality(logger, encoderName, codecContext, encOpts, quality);
            return;
        }

        var average = rate.Bitrate is { } bps and > 0 ? bps : 0;
        var ceiling = average > 0 && rate.MaxBitrate is { } max and > 0 ? Math.Max(max, average) : 0;
        var constant = average > 0 && ceiling == average;

        if (average > 0)
            codecContext->bit_rate = average;

        if (ceiling > 0)
        {
            codecContext->rc_max_rate = ceiling;
            codecContext->rc_buffer_size = ceiling;
        }

        // libvpx верит CBR только когда все три числа равны; nvenc и amf хотят явного rc=cbr.
        if (constant)
        {
            codecContext->rc_min_rate = average;
            if (encoderName.EndsWith("_nvenc") || encoderName.EndsWith("_amf"))
                encOpts["rc"] = "cbr";
        }

        logger.LogInformation("[{Encoder}] rate control: {Mode} {Values}", encoderName,
            average == 0 ? "encoder default" : constant ? "cbr" : ceiling > 0 ? "capped vbr" : "abr",
            average == 0 ? "-" : ceiling > 0 ? $"{average}..{ceiling} bps" : $"{average} bps");
    }

    /// <summary>Качество 0..100 - в шкалу кодировщика, где меньше = лучше: crf у x264/libvpx, qp у
    /// nvenc/amf, ICQ у qsv. Где перевода нет - остаётся решение энкодера, и об этом пишет лог.</summary>
    private static void ApplyQuality(ILogger logger, string encoderName, AVCodecContext* codecContext,
        Dictionary<string, string> encOpts, int quality)
    {
        var q = Math.Clamp(quality, 0, 100);
        var quant = (int)Math.Round(51.0 * (100 - q) / 100);
        string spelling;

        if (encoderName.StartsWith("libx26"))
        {
            // x264/x265 принимают дробный crf - целое округление съело бы четверть шкалы.
            var crf = FormattableString.Invariant($"{51.0 * (100 - q) / 100:F2}");
            encOpts["crf"] = crf;
            spelling = $"crf {crf}";
        }
        else if (encoderName.StartsWith("libvpx"))
        {
            var crf = (int)Math.Round(63.0 * (100 - q) / 100);
            encOpts["crf"] = FormattableString.Invariant($"{crf}");
            spelling = $"crf {crf}";
        }
        else if (encoderName.EndsWith("_nvenc"))
        {
            encOpts["qp"] = FormattableString.Invariant($"{quant}");
            spelling = $"qp {quant}";
        }
        else if (encoderName.EndsWith("_amf"))
        {
            // amf сам переводит наличие qp_* в CQP, перекрывая rc; b-кадров у нас нет - qp_b не нужен.
            var qp = FormattableString.Invariant($"{quant}");
            encOpts["qp_i"] = qp;
            encOpts["qp_p"] = qp;
            spelling = $"qp {qp}";
        }
        else if (encoderName.EndsWith("_qsv"))
        {
            // qsv читает ICQ из global_quality напрямую и обрезает до 1..51, где 1 - лучшее качество.
            var icq = Math.Max(1, quant);
            codecContext->global_quality = icq;
            spelling = $"ICQ {icq}";
        }
        else
        {
            spelling = "нет перевода шкалы - решение энкодера";
        }

        logger.LogInformation("[{Encoder}] rate control: quality {Quality}/100 -> {Spelling}",
            encoderName, q, spelling);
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

            AVCodecID.AV_CODEC_ID_VP8 => new Dictionary<string, string>
            {
                ["deadline"] = "realtime",
                ["cpu-used"] = "8",
                // libvpx defaults to lag-in-frames=25: the encoder buffers ~25 frames, emits video
                // in bursts ~1s behind real time and desyncs from audio. For live we need one-in
                // one-out, so disable the lookahead/alt-ref (otherwise MSE muxers distort timestamps).
                ["lag-in-frames"] = "0",
                ["auto-alt-ref"] = "0",
            },

            AVCodecID.AV_CODEC_ID_VP9 => new Dictionary<string, string>
            {
                ["deadline"] = "realtime",
                ["cpu-used"] = "8",
                ["lag-in-frames"] = "0",
                ["auto-alt-ref"] = "0",
                ["row-mt"] = "1", // row-based multithreading: big realtime speed-up at 1080p
            },

            AVCodecID.AV_CODEC_ID_MPEG2VIDEO => new Dictionary<string, string>
            {
                ["profile"] = "main"
            },
            AVCodecID.AV_CODEC_ID_MJPEG => new Dictionary<string, string>
            {
                ["huffman"] = "0",
                // RTP/JPEG (RFC 2435) ждёт две таблицы квантования, даже если они совпадают.
                ["force_duplicated_matrix"] = "1"
            },

            AVCodecID.AV_CODEC_ID_MPEG4 => new Dictionary<string, string>(),

            _ => new Dictionary<string, string>()
        };
    }
}
