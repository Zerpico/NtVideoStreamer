using System.ComponentModel;
using System.Runtime.CompilerServices;
using FFmpeg.AutoGen;
using Microsoft.Extensions.Logging;
using NtStreamer.Core.Models;

namespace NtStreamer.Codec.Demuxer.FFmpegUtils;

internal static class Extensions
{
    /// <summary>Проверяет, равен ли объект хотя бы одному из заданных.</summary>
    /// <typeparam name="T">Тип объектов.</typeparam>
    /// <param name="value">Проверяемый объект.</param>
    /// <param name="valueToCompare">Объекты для сравнения.</param>
    /// <returns>true, если объект равен хотя бы одному из заданных</returns>
    public static bool IsMatch<T>(this T value, params T[] valueToCompare)
        where T : struct, Enum
    {
        foreach (T x in valueToCompare)
        {
            if (value.Equals(x))
            {
                return true;
            }
        }

        return false;
    }

    public static bool IsMatch(this AVCodecID value, params AVCodecID[] valueToCompare)
    {
        foreach (AVCodecID x in valueToCompare)
        {
            if (value.Equals(x))
            {
                return true;
            }
        }

        return false;
    }

    public static bool IsMatch(this CodecType value, params CodecType[] valueToCompare)
    {
        foreach (CodecType x in valueToCompare)
        {
            if (value.Equals(x))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Нормализует значение enum: обрезает prefix и приводит к lowercase</summary>
    internal static string FormatEnum(this Enum value, int charsToTrim) => value.ToString().Substring(charsToTrim).ToLower();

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
    /// Отображает CodecType пайплайна в FFmpeg AVCodecID. Числовые значения CodecType намеренно совпадают с AVCodecID
    /// </summary>
    public static AVCodecID ToAvCodecId(this CodecType codecType) => (AVCodecID)(int)codecType;

    /// <summary>Отображает FFmpeg AVCodecID в CodecType пайплайна.</summary>
    public static CodecType ToCodecType(this AVCodecID codecId) => (CodecType)(int)codecId;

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