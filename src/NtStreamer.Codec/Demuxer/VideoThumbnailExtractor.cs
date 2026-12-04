using FFmpeg.AutoGen;
using NtStreamer.Codec.Encoder;

namespace NtStreamer.Codec.Demuxer;

/// <summary>
/// Одноразовое извлечение превью-кадра из открытого контейнера: software-декод первого
/// кадра, масштабирование до targetWidth и JPEG-кодирование. Возвращает null при любой
/// ошибке - превью не критично для разбора медиа, поэтому ошибки не пробрасываются.
/// </summary>
internal static unsafe class VideoThumbnailExtractor
{
    public static byte[]? TryExtract(AVFormatContext* fmtCtx, int targetWidth)
    {
        if (fmtCtx == null || targetWidth < 2)
            return null;

        AVCodecContext* decoder = null;
        AVFrame* frame = null;
        AVPacket* packet = null;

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

            return JpegFrameEncoder.EncodeFrame(frame, dstWidth, dstHeight, quality: null);
        }
        catch
        {
            return null;
        }
        finally
        {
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
}
