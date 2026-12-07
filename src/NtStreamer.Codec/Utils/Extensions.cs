using System.Runtime.CompilerServices;
using FFmpeg.AutoGen;
using Microsoft.Extensions.Logging;
using NtStreamer.Core.Models;
using NtStreamer.Core.Models.Devices;

namespace NtStreamer.Codec.Demuxer.FFmpegUtils;

internal static class Extensions
{
    /// <summary>Проверяет, что код не ошибка, иначе бросает FFmpegException</summary>
    /// <param name="errorCode">Код возврата метода</param>
    /// <param name="exceptionMessage">Текст исключения</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void ThrowIfError(this int errorCode, string exceptionMessage)
    {
        if (errorCode < 0)
        {
            throw new FFmpegException(exceptionMessage, errorCode);
        }
    }

    public static AVPixelFormat FixLegacyFormat(AVPixelFormat format) => format switch
    {
        AVPixelFormat.AV_PIX_FMT_YUVJ420P => AVPixelFormat.AV_PIX_FMT_YUV420P,
        AVPixelFormat.AV_PIX_FMT_YUVJ422P => AVPixelFormat.AV_PIX_FMT_YUV422P,
        AVPixelFormat.AV_PIX_FMT_YUVJ444P => AVPixelFormat.AV_PIX_FMT_YUV444P,
        AVPixelFormat.AV_PIX_FMT_YUVJ440P => AVPixelFormat.AV_PIX_FMT_YUV440P,
        AVPixelFormat.AV_PIX_FMT_YUVJ411P => AVPixelFormat.AV_PIX_FMT_YUV411P,
        _ => format,
    };

    /// <summary>
    /// Формат сэмплов FFmpeg для interleaved PCM и размер сэмпла во входном буфере.
    /// Упакованного 24-битного формата в FFmpeg нет: S24 расширяется до S32 при копировании.
    /// </summary>
    public static (AVSampleFormat Format, int BytesPerSample) ToSampleFormat(this CodecType codec) => codec switch
    {
        CodecType.PCM_U8 => (AVSampleFormat.AV_SAMPLE_FMT_U8, 1),
        CodecType.PCM_S16LE => (AVSampleFormat.AV_SAMPLE_FMT_S16, 2),
        CodecType.PCM_S24LE => (AVSampleFormat.AV_SAMPLE_FMT_S32, 3),
        CodecType.PCM_S32LE => (AVSampleFormat.AV_SAMPLE_FMT_S32, 4),
        CodecType.PCM_F32LE => (AVSampleFormat.AV_SAMPLE_FMT_FLT, 4),
        CodecType.PCM_F64LE => (AVSampleFormat.AV_SAMPLE_FMT_DBL, 8),
        _ => throw new CaptureModeNotSupportedException($"Формат звука {codec} не поддерживается."),
    };

    /// <summary>
    /// Логирует hw frames pool, привязанный к codec-контексту. Сравнение ctx-указателя
    /// декодера и энкодера показывает, переиспользуется ли пул (без копии между устройствами).
    /// Разные указатели у QSV обычно дают "Error submitting the frame for encoding"
    /// </summary>
    public unsafe static void LogHwFramesContext(ILogger logger, LogLevel logLevel, string role, AVBufferRef* framesRef)
    {
        if (framesRef == null)
        {
            logger.Log(logLevel, "{Role} hw_frames_ctx: <none> (software path)", role);
            return;
        }

        var fctx = (AVHWFramesContext*)framesRef->data;
        logger.Log(logLevel,
            "{Role} hw pool: ctx=0x{Ptr:X} fmt={Fmt} sw={Sw} {W}x{H} pool={Pool}",
            role, (nint)framesRef->data, fctx->format, fctx->sw_format, fctx->width, fctx->height, fctx->initial_pool_size);
    }
}