using FFmpeg.AutoGen;
using NtStreamer.Core.Abstractions.Devices;
using NtStreamer.Core.Models;
using NtStreamer.Core.Models.Devices;

namespace NtStreamer.Codec.Encoder;

/// <summary>
/// JPEG из кадра устройства: MJPEG через mjpeg2jpeg, сырые кадры через энкодер FFmpeg.
/// </summary>
internal sealed unsafe class JpegFrameEncoder : IJpegFrameEncoder
{
    /// <summary> qscale MJPEG-энкодера: 2 - лучшее качество, 31 - худшее </summary>
    private const int SnapshotQuality = 3;

    private static readonly AVPixelFormat[] PreferredJpegFormats =
    [
        AVPixelFormat.AV_PIX_FMT_YUVJ420P,
        AVPixelFormat.AV_PIX_FMT_YUV420P,
        AVPixelFormat.AV_PIX_FMT_YUVJ422P,
    ];

    public byte[] Encode(CapturedFrame frame)
    {
        if (frame.Width < 2 || frame.Height < 2)
        {
            throw new CaptureModeNotSupportedException($"Кадр {frame.Width}x{frame.Height} слишком мал.");
        }

        if (frame.Format.Codec == CodecType.MJPEG)
        {
            return FilterMjpeg(frame.Data);
        }

        if (frame.Format.PixelFormat is not { } pixelFormat)
        {
            throw new CaptureModeNotSupportedException($"Формат кадра '{frame.Format}' не поддерживается для снимка.");
        }

        return EncodeRaw(frame, (AVPixelFormat)(int)pixelFormat);
    }

    /// <summary>
    /// Масштабировать кадр до <paramref name="width"/>x<paramref name="height"/> и закодировать в JPEG.
    /// null - FFmpeg не смог. <paramref name="quality"/> - qscale; null - настройки энкодера по умолчанию.
    /// </summary>
    internal static byte[]? EncodeFrame(AVFrame* source, int width, int height, int? quality)
    {
        AVCodecContext* encoder = null;
        AVFrame* scaled = null;
        AVPacket* encoded = null;
        SwsContext* sws = null;

        try
        {
            var jpegCodec = ffmpeg.avcodec_find_encoder(AVCodecID.AV_CODEC_ID_MJPEG);
            if (jpegCodec == null)
                return null;
            var jpegFormat = ChooseJpegFormat(jpegCodec);

            sws = ffmpeg.sws_getContext(
                source->width, source->height, (AVPixelFormat)source->format,
                width, height, jpegFormat,
                (int)SwsFlags.SWS_BILINEAR, null, null, null);
            if (sws == null)
                return null;

            scaled = ffmpeg.av_frame_alloc();
            if (scaled == null)
                return null;
            scaled->format = (int)jpegFormat;
            scaled->width = width;
            scaled->height = height;
            if (ffmpeg.av_frame_get_buffer(scaled, 2) < 0)
                return null;

            ffmpeg.sws_scale(sws, source->data, source->linesize, 0, source->height, scaled->data, scaled->linesize);

            encoder = ffmpeg.avcodec_alloc_context3(jpegCodec);
            if (encoder == null)
                return null;
            encoder->width = width;
            encoder->height = height;
            encoder->pix_fmt = jpegFormat;
            encoder->time_base = new AVRational { num = 1, den = 25 };
            encoder->framerate = new AVRational { num = 25, den = 1 };
            if (quality is { } q)
            {
                encoder->flags |= ffmpeg.AV_CODEC_FLAG_QSCALE;
                encoder->global_quality = q * ffmpeg.FF_QP2LAMBDA;
                scaled->quality = encoder->global_quality;
            }

            if (ffmpeg.avcodec_open2(encoder, jpegCodec, null) < 0)
                return null;

            scaled->pts = 0;
            if (ffmpeg.avcodec_send_frame(encoder, scaled) < 0)
                return null;

            encoded = ffmpeg.av_packet_alloc();
            if (encoded == null)
                return null;
            if (ffmpeg.avcodec_receive_packet(encoder, encoded) < 0)
                return null;
            if (encoded->size <= 0 || encoded->data == null)
                return null;

            return new ReadOnlySpan<byte>(encoded->data, encoded->size).ToArray();
        }
        finally
        {
            if (encoded != null)
                ffmpeg.av_packet_free(&encoded);
            if (sws != null)
                ffmpeg.sws_freeContext(sws);
            if (encoder != null)
                ffmpeg.avcodec_free_context(&encoder);
            if (scaled != null)
                ffmpeg.av_frame_free(&scaled);
        }
    }

    private static byte[] EncodeRaw(CapturedFrame frame, AVPixelFormat format)
    {
        var linesizes = new int_array4();
        if (ffmpeg.av_image_fill_linesizes(ref linesizes, format, frame.Width) < 0)
        {
            throw new CaptureModeNotSupportedException($"Формат кадра '{frame.Format}' не поддерживается для снимка.");
        }

        // Драйвер может выравнивать строки: шаг первой плоскости берём из кадра, остальные - пропорционально.
        // Если с таким шагом кадр не помещается в буфер, значит буфер уже плотный (так его отдаёт
        // IMFMediaBuffer.Lock) - остаёмся на минимальном шаге.
        var padded = linesizes;
        int stride = Math.Abs(frame.Stride);
        if (stride > linesizes[0])
        {
            int minimal = linesizes[0];
            for (uint i = 0; i < 4; i++)
            {
                if (padded[i] > 0)
                {
                    padded[i] = (int)((long)padded[i] * stride / minimal);
                }
            }
        }

        fixed (byte* data = frame.Data)
        {
            var planes = new byte_ptrArray4();
            int required = ffmpeg.av_image_fill_pointers(ref planes, format, frame.Height, data, padded);
            if (required >= 0 && required <= frame.Data.Length)
            {
                linesizes = padded;
            }
            else
            {
                required = ffmpeg.av_image_fill_pointers(ref planes, format, frame.Height, data, linesizes);
            }

            if (required < 0 || required > frame.Data.Length)
            {
                throw new CaptureModeNotSupportedException(
                    $"Кадр {frame.Width}x{frame.Height} {frame.Format} неполный: {frame.Data.Length} байт из {Math.Max(required, 0)}.");
            }

            var source = ffmpeg.av_frame_alloc();
            try
            {
                source->format = (int)format;
                source->width = frame.Width;
                source->height = frame.Height;
                for (uint i = 0; i < 4; i++)
                {
                    source->data[i] = planes[i];
                    source->linesize[i] = linesizes[i];
                }

                // Отрицательный шаг - кадр снизу вверх (RGB у Media Foundation): начинаем с последней строки.
                if (frame.Stride < 0)
                {
                    source->data[0] += (long)(frame.Height - 1) * source->linesize[0];
                    source->linesize[0] = -source->linesize[0];
                }

                return EncodeFrame(source, frame.Width & ~1, frame.Height & ~1, SnapshotQuality)
                       ?? throw new InvalidOperationException("FFmpeg не смог закодировать кадр в JPEG.");
            }
            finally
            {
                ffmpeg.av_frame_free(&source);
            }
        }
    }

    private static byte[] FilterMjpeg(byte[] data)
    {
        AVBSFContext* context = null;
        AVPacket* packet = null;

        try
        {
            var filter = ffmpeg.av_bsf_get_by_name("mjpeg2jpeg");
            if (filter == null || ffmpeg.av_bsf_alloc(filter, &context) < 0)
                return data;

            context->par_in->codec_type = AVMediaType.AVMEDIA_TYPE_VIDEO;
            context->par_in->codec_id = AVCodecID.AV_CODEC_ID_MJPEG;
            if (ffmpeg.av_bsf_init(context) < 0)
                return data;

            packet = ffmpeg.av_packet_alloc();
            fixed (byte* dataPtr = &data[0])
            {
                packet->data = dataPtr;
                packet->size = data.Length;

                if (ffmpeg.av_bsf_send_packet(context, packet) < 0)
                    return data;
                if (ffmpeg.av_bsf_receive_packet(context, packet) < 0)
                    return data;
                if (packet->data == null || packet->size <= 0)
                    return data;
            }

            return new ReadOnlySpan<byte>(packet->data, packet->size).ToArray();
        }
        catch (Exception)
        {
            return data;
        }
        finally
        {
            if (packet != null)
                ffmpeg.av_packet_free(&packet);
            if (context != null)
                ffmpeg.av_bsf_free(&context);
        }
    }

    /// <summary>Поддерживаемый MJPEG-энкодером формат, предпочитая full-range JPEG-варианты.</summary>
    private static AVPixelFormat ChooseJpegFormat(AVCodec* codec)
    {
        if (codec->pix_fmts == null)
            return AVPixelFormat.AV_PIX_FMT_YUV420P;

        foreach (var preferred in PreferredJpegFormats)
        {
            for (var i = 0; codec->pix_fmts[i] != AVPixelFormat.AV_PIX_FMT_NONE; i++)
            {
                if (codec->pix_fmts[i] == preferred)
                    return preferred;
            }
        }

        return codec->pix_fmts[0];
    }
}
