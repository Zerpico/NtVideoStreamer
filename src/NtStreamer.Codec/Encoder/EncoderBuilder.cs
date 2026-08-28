using FFmpeg.AutoGen;
using NtStreamer.Codec.Demuxer.Helpers;
using NtStreamer.Core.Abstractions.Codecs;
using NtStreamer.Core.Models;

namespace NtStreamer.Codec.Encoder;


internal unsafe class EncoderBuilder : IEncoderBuilder
{
    public IMediaEncoder CreateVideoEncoder(CodecType codecType, int width, int height, int fps,
        bool globalHeader = false)
    {
        AVCodecContext* codecContext = null;
        try
        {
            var codecId = GetCodecId(codecType);
            var selectedEncoder = ffmpeg.avcodec_find_encoder(codecId);
            if (selectedEncoder == null)
                throw new InvalidOperationException(
                    $"Cannot find encoder for codec {codecType}");

            codecContext = ffmpeg.avcodec_alloc_context3(selectedEncoder);
            codecContext->width = width;
            codecContext->height = height;
            codecContext->pix_fmt = codecType == CodecType.MJPEG ? AVPixelFormat.AV_PIX_FMT_YUVJ420P : AVPixelFormat.AV_PIX_FMT_YUV420P;
            codecContext->time_base = new AVRational { num = 1, den = fps };
            codecContext->framerate = new AVRational { num = fps, den = 1 };
            codecContext->max_b_frames = 0;

            if (selectedEncoder->id == AVCodecID.AV_CODEC_ID_H264
                || selectedEncoder->id == AVCodecID.AV_CODEC_ID_HEVC
                || selectedEncoder->id == AVCodecID.AV_CODEC_ID_VVC)
            {
                codecContext->gop_size = fps * 2;
                codecContext->thread_count = Math.Max(1, Environment.ProcessorCount / 4);
                if (globalHeader)
                    codecContext->flags |= ffmpeg.AV_CODEC_FLAG_GLOBAL_HEADER;
            }

            var encOpts = GetEncoderOptions(selectedEncoder->id);

            AVDictionary* opts = null;
            foreach (var opt in encOpts)
                ffmpeg.av_dict_set(&opts, opt.Key, opt.Value, 0);

            // Открываем кодировщик
            if (ffmpeg.avcodec_open2(codecContext, selectedEncoder, &opts) < 0)
                throw new Exception("Could not open codec");

            ffmpeg.av_dict_free(&opts);

            var encoderConfig = new VideoEncoderConfig(width, height, fps);
            var encoder = new MediaEncoder(codecContext, encoderConfig, codecType);
            return encoder;
        }
        catch (Exception)
        {
            if (codecContext != null)
            {
                ffmpeg.avcodec_free_context(&codecContext);
            }
            throw;
        }
    }

    public IMediaEncoder CreateAudioEncoder(CodecType codecType, int sampleRate, int channels, int bitrate)
    {
        AVCodecContext* codecContext = null;
        try
        {
            var codecId = GetCodecId(codecType);
            var selectedEncoder = ffmpeg.avcodec_find_encoder(codecId);
            if (selectedEncoder == null)
                throw new InvalidOperationException($"Cannot find encoder for codec {codecType}");

            codecContext = ffmpeg.avcodec_alloc_context3(selectedEncoder);

            // Opus требует строго 48000 Hz на уровне контекста
            if (selectedEncoder->id == AVCodecID.AV_CODEC_ID_OPUS && sampleRate != 48000)
            {
                // Примечание: ресемплинг должен происходить до энкодера (например, через aresample filter)
                sampleRate = 48000;
            }

            codecContext->sample_rate = sampleRate;
            codecContext->bit_rate = bitrate;
            codecContext->time_base = new AVRational { num = 1, den = sampleRate };
            codecContext->sample_fmt = GetSupportedSampleFormat(selectedEncoder);
            ffmpeg.av_channel_layout_from_mask(&codecContext->ch_layout, channels == 2 ? MathHelper.AvChLayoutStereo : MathHelper.AvChLayoutMono);

            var encOpts = new Dictionary<string, string>();

            // cпецифичные настройки кодеков
            switch (selectedEncoder->id)
            {
                case AVCodecID.AV_CODEC_ID_AAC:
                    encOpts["profile"] = "aac_low";
                    break;

                case AVCodecID.AV_CODEC_ID_MP3:
                    encOpts["compression_level"] = "5"; // от 0 до 9
                    break;

                case AVCodecID.AV_CODEC_ID_OPUS:
                    encOpts["application"] = "audio"; // "voip" (для речи), "audio" (для музыки), "lowdelay"
                    encOpts["vbr"] = "on"; // Variable BitRate
                    break;
            }

            AVDictionary* opts = null;
            foreach (var opt in encOpts)
                ffmpeg.av_dict_set(&opts, opt.Key, opt.Value, 0);

            if (ffmpeg.avcodec_open2(codecContext, selectedEncoder, &opts) < 0)
                throw new Exception("Could not open audio codec");

            ffmpeg.av_dict_free(&opts);

            var encoderConfig = new AudioEncoderConfig(sampleRate, channels);
            return new MediaEncoder(codecContext, encoderConfig, codecType);
        }
        catch (Exception)
        {
            if (codecContext != null)
                ffmpeg.avcodec_free_context(&codecContext);
            throw;
        }
    }

    public IMediaEncoder CreateSubtitleEncoder(CodecType codecType)
    {
        // есть 2 вида субтитров: Текстовые (SRT, MOV_TEXT) требуют только time_base; Растровые (DVD Subtitle, DVB) требуют width, height и pix_fmt.
        // растровые субтитры не поддерживаем !!!
        AVCodecContext* codecContext = null;
        try
        {
            var codecId = GetCodecId(codecType);
            var selectedEncoder = ffmpeg.avcodec_find_encoder(codecId);
            if (selectedEncoder == null)
                throw new InvalidOperationException($"Cannot find subtitle encoder for codec {codecType}");

            codecContext = ffmpeg.avcodec_alloc_context3(selectedEncoder);

            // Для субтитров time_base критичен (обычно 1/1000 для миллисекунд)
            codecContext->time_base = new AVRational { num = 1, den = 1000 };

            switch (selectedEncoder->id)
            {
                case AVCodecID.AV_CODEC_ID_MOV_TEXT: // Стандарт для MP4
                case AVCodecID.AV_CODEC_ID_SUBRIP:   // SRT
                case AVCodecID.AV_CODEC_ID_WEBVTT:
                case AVCodecID.AV_CODEC_ID_SSA:
                case AVCodecID.AV_CODEC_ID_ASS:
                    break;

            }

            // Для субтитров словари опций обычно не нужны
            if (ffmpeg.avcodec_open2(codecContext, selectedEncoder, null) < 0)
                throw new Exception("Could not open subtitle codec");

            return new MediaEncoder(codecContext, default, codecType);
        }
        catch (Exception)
        {
            if (codecContext != null)
                ffmpeg.avcodec_free_context(&codecContext);
            throw;
        }
    }

    private static AVSampleFormat GetSupportedSampleFormat(AVCodec* encoder, AVSampleFormat preferred = AVSampleFormat.AV_SAMPLE_FMT_FLTP)
    {
        var fmts = encoder->sample_fmts;
        if (fmts == null)
            return preferred;

        // ищем предпочтительный
        for (int i = 0; fmts[i] != AVSampleFormat.AV_SAMPLE_FMT_NONE; i++)
        {
            if (fmts[i] == preferred)
                return preferred;
        }

        // ищем запасной (Planar S16 часто хорошо поддерживается)
        for (int i = 0; fmts[i] != AVSampleFormat.AV_SAMPLE_FMT_NONE; i++)
        {
            if (fmts[i] == AVSampleFormat.AV_SAMPLE_FMT_S16P)
                return AVSampleFormat.AV_SAMPLE_FMT_S16P;
        }

        // Возвращаем первый доступный, если ничего не подошло
        return fmts[0];
    }

    private static AVCodecID GetCodecId(CodecType codecType)
    {
        return codecType switch
        {
            //видео
            CodecType.MPEG2VIDEO => AVCodecID.AV_CODEC_ID_MPEG2VIDEO,
            CodecType.MPEG4 => AVCodecID.AV_CODEC_ID_MPEG4,
            CodecType.MJPEG => AVCodecID.AV_CODEC_ID_MJPEG,
            CodecType.H264 => AVCodecID.AV_CODEC_ID_H264,
            CodecType.HEVC => AVCodecID.AV_CODEC_ID_HEVC,
            CodecType.VVC => AVCodecID.AV_CODEC_ID_VVC,
            CodecType.VP8 => AVCodecID.AV_CODEC_ID_VP8,
            CodecType.VP9 => AVCodecID.AV_CODEC_ID_VP9,

            //аудио
            CodecType.AAC => AVCodecID.AV_CODEC_ID_AAC,
            CodecType.MP3 => AVCodecID.AV_CODEC_ID_MP3,
            CodecType.OPUS => AVCodecID.AV_CODEC_ID_OPUS,

            // субтитры
            CodecType.MOV_TEXT => AVCodecID.AV_CODEC_ID_MOV_TEXT, // MP4
            CodecType.SUBRIP => AVCodecID.AV_CODEC_ID_SUBRIP,     // SRT
            CodecType.WEBVTT => AVCodecID.AV_CODEC_ID_WEBVTT,
            CodecType.DVD_SUBTITLE => AVCodecID.AV_CODEC_ID_DVD_SUBTITLE,
            _ => throw new ArgumentException($"Unsupported codec type: {codecType}")
        };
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
                //["strict_std_compliance"] = "unofficial",
                ["huffman"] = "0"
            },

            AVCodecID.AV_CODEC_ID_MPEG4 => new Dictionary<string, string>(),

            _ => new Dictionary<string, string>()
        };
    }
}
