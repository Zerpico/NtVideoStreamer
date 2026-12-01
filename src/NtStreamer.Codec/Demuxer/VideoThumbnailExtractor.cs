using FFmpeg.AutoGen;

namespace NtStreamer.Codec.Demuxer;

/// <summary>
/// Одноразовое извлечение превью-кадра из открытого контейнера: software-декод первого
/// кадра, масштабирование до targetWidth и JPEG-кодирование. Возвращает null при любой
/// ошибке - превью не критично для разбора медиа, поэтому ошибки не пробрасываются.
/// </summary>
internal static unsafe class VideoThumbnailExtractor
{
    private static readonly AVPixelFormat[] _preferredJpegFormats =
    [
        AVPixelFormat.AV_PIX_FMT_YUVJ420P,
        AVPixelFormat.AV_PIX_FMT_YUV420P,
        AVPixelFormat.AV_PIX_FMT_YUVJ422P,
    ];

    public static byte[]? TryExtract(AVFormatContext* fmtCtx, int targetWidth)
    {
        if (fmtCtx == null || targetWidth < 2)
            return null;

        AVCodecContext* decoder = null;
        AVCodecContext* encoder = null;
        AVFrame* frame = null;
        AVFrame* scaled = null;
        AVPacket* packet = null;
        AVPacket* encoded = null;
        SwsContext* sws = null;

        try
        {
            var streamIndex = ffmpeg.av_find_best_stream(
                fmtCtx, AVMediaType.AVMEDIA_TYPE_VIDEO, -1, -1, null, 0);
            if (streamIndex < 0)
                return null;

            var stream = fmtCtx->streams[streamIndex];
            var decoderCodec = ffmpeg.avcodec_find_decoder(stream->codecpar->codec_id);
            if (decoderCodec == null)
                return null;

            decoder = ffmpeg.avcodec_alloc_context3(decoderCodec);
            if (decoder == null)
                return null;

            ffmpeg.avcodec_parameters_to_context(decoder, stream->codecpar);
            if (ffmpeg.avcodec_open2(decoder, decoderCodec, null) < 0)
                return null;

            frame = ffmpeg.av_frame_alloc();
            packet = ffmpeg.av_packet_alloc();
            if (frame == null || packet == null)
                return null;

            if (!TryDecodeFirstFrame(fmtCtx, decoder, frame, packet, streamIndex))
                return null;

            int srcWidth = frame->width;
            int srcHeight = frame->height;
            if (srcWidth < 2 || srcHeight < 2)
                return null;

            int dstWidth = Math.Min(targetWidth, srcWidth) & ~1;
            if (dstWidth < 2)
                dstWidth = 2;
            int dstHeight = (int)Math.Round((double)srcHeight * dstWidth / srcWidth) & ~1;
            if (dstHeight < 2)
                dstHeight = 2;

            var jpegCodec = ffmpeg.avcodec_find_encoder(AVCodecID.AV_CODEC_ID_MJPEG);
            if (jpegCodec == null)
                return null;
            var jpegFormat = ChooseJpegFormat(jpegCodec);

            sws = ffmpeg.sws_getContext(
                srcWidth, srcHeight, (AVPixelFormat)frame->format,
                dstWidth, dstHeight, jpegFormat,
                (int)SwsFlags.SWS_BILINEAR, null, null, null);
            if (sws == null)
                return null;

            scaled = ffmpeg.av_frame_alloc();
            if (scaled == null)
                return null;
            scaled->format = (int)jpegFormat;
            scaled->width = dstWidth;
            scaled->height = dstHeight;
            if (ffmpeg.av_frame_get_buffer(scaled, 2) < 0)
                return null;

            ffmpeg.sws_scale(sws, frame->data, frame->linesize, 0, srcHeight, scaled->data, scaled->linesize);

            encoder = ffmpeg.avcodec_alloc_context3(jpegCodec);
            if (encoder == null)
                return null;
            encoder->width = dstWidth;
            encoder->height = dstHeight;
            encoder->pix_fmt = jpegFormat;
            encoder->time_base = new AVRational { num = 1, den = 25 };
            encoder->framerate = new AVRational { num = 25, den = 1 };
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
        catch
        {
            return null;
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
            if (frame != null)
                ffmpeg.av_frame_free(&frame);
            if (packet != null)
                ffmpeg.av_packet_free(&packet);
            if (decoder != null)
                ffmpeg.avcodec_free_context(&decoder);
        }
    }

    /// <summary>Первый декодированный кадр видео-трека; null, если не удалось.</summary>
    private static bool TryDecodeFirstFrame(
        AVFormatContext* fmtCtx,
        AVCodecContext* decoder,
        AVFrame* frame,
        AVPacket* packet,
        int streamIndex)
    {
        while (ffmpeg.av_read_frame(fmtCtx, packet) >= 0)
        {
            if (packet->stream_index != streamIndex)
            {
                ffmpeg.av_packet_unref(packet);
                continue;
            }

            var send = ffmpeg.avcodec_send_packet(decoder, packet);
            if (send == ffmpeg.AVERROR(ffmpeg.EAGAIN))
            {
                // Внутренний буфер декодера полон: сливаем кадр и пробуем тот же пакет снова.
                if (ffmpeg.avcodec_receive_frame(decoder, frame) == 0)
                {
                    ffmpeg.av_packet_unref(packet);
                    return true;
                }

                send = ffmpeg.avcodec_send_packet(decoder, packet);
            }

            ffmpeg.av_packet_unref(packet);
            if (send < 0 && send != ffmpeg.AVERROR(ffmpeg.EAGAIN))
                continue;

            var receive = ffmpeg.avcodec_receive_frame(decoder, frame);
            if (receive == 0)
                return true;
            if (receive != ffmpeg.AVERROR(ffmpeg.EAGAIN))
                return false;
        }

        return false;
    }

    /// <summary>Поддерживаемый MJPEG-энкодером формат, предпочитая full-range JPEG-варианты.</summary>
    private static AVPixelFormat ChooseJpegFormat(AVCodec* codec)
    {
        if (codec->pix_fmts == null)
            return AVPixelFormat.AV_PIX_FMT_YUV420P;

        foreach (var preferred in _preferredJpegFormats)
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
