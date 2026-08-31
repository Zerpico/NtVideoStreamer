using System.ComponentModel;
using System.Runtime.CompilerServices;
using FFmpeg.AutoGen;
using Microsoft.Extensions.Logging;
using NtStreamer.Core.Models;

namespace NtStreamer.Codec.Demuxer.FFmpegUtils;

internal static class Extensions
{
    /// <summary> Gets the <see cref="DescriptionAttribute"/> value of the specified enumeration value. </summary>
    /// <param name="value">The enum value.</param>
    /// <returns>The description attribute string of this enum value.</returns>
    public static string GetDescription(this EncoderPreset value)
    {
        var field = value.GetType().GetField(value.ToString());
        ArgumentNullException.ThrowIfNull(field);
        return Attribute.GetCustomAttribute(field, typeof(DescriptionAttribute)) is DescriptionAttribute attribute
            ? attribute.Description : value.ToString();
    }
    /// <summary> Checks if this object is equal to at least one of specified objects. </summary>
    /// <typeparam name="T">Type of the objects.</typeparam>
    /// <param name="value">This object.</param>
    /// <param name="valueToCompare">Objects to check.</param>
    /// <returns><see langword="true"/> is the object is equal to at least one of specified objects.</returns>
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

    /// <summary> Normalizes this enumeration value to lowercase string with trim char </summary>
    internal static string FormatEnum(this Enum value, int charsToTrim) => value.ToString().Substring(charsToTrim).ToLower();

    /// <summary> Checks if specified integer is error code and throws an <see cref="FFmpegException"/>. </summary>
    /// <param name="errorCode">The exit code returned by a method.</param>
    /// <param name="exceptionMessage">The exception message.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void ThrowIfError(this int errorCode, string exceptionMessage)
    {
        if (errorCode < 0)
        {
            throw new FFmpegException(exceptionMessage, errorCode);
        }
    }

    /// <summary> Gets video frame rate as a FFmpeg <see cref="AVRational"/> value. </summary>
    internal static AVRational GetFramerateRational(this VideoEncoderSettings config) =>
        new() { num = config.Framerate, den = 1 };

    /// <summary> Gets the calculated time base for the video stream. </summary>
    internal static AVRational GetTimeBase(this VideoEncoderSettings config) =>
        new() { num = config.GetFramerateRational().den, den = config.GetFramerateRational().num };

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
    /// Maps a pipeline <see cref="CodecType"/> to an FFmpeg <see cref="AVCodecID"/>.
    /// The numeric values of <see cref="CodecType"/> intentionally match <see cref="AVCodecID"/>.
    /// </summary>
    public static AVCodecID ToAvCodecId(this CodecType codecType) => (AVCodecID)(int)codecType;

    /// <summary>
    /// Maps an FFmpeg <see cref="AVCodecID"/> to a pipeline <see cref="CodecType"/>.
    /// </summary>
    public static CodecType ToCodecType(this AVCodecID codecId) => (CodecType)(int)codecId;


    /// <summary>
    /// Logs the hardware frames pool bound to a codec context. Comparing the <c>ctx</c> pointer of the decoder and
    /// the encoder tells whether the same pool is reused (no cross-device copy). Different pointers for a QSV encoder
    /// usually cause "Error submitting the frame for encoding".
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