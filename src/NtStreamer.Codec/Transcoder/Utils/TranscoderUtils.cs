using FFmpeg.AutoGen;
using Microsoft.Extensions.Logging;
using NtStreamer.Core.Models;
using System.Runtime.InteropServices;

namespace NtStreamer.Codec.Transcoder.Utils;

/// <summary>
/// Helper methods for the transcoding pipeline: error handling, codec mapping and timestamp conversions.
/// </summary>
public static unsafe class TranscoderUtils
{
    public const ulong AvChLayoutMono = 4;
    public const ulong AvChLayoutStereo = 3;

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
    /// Converts a timestamp expressed in <paramref name="timeBase"/> units to a <see cref="TimeSpan"/>.
    /// Uses tick-precision math (no floating point rounding).
    /// </summary>
    public static TimeSpan ToTimeSpanExact(this long timestamp, AVRational timeBase)
    {
        if (timeBase.den == 0)
            return TimeSpan.Zero;

        return TimeSpan.FromTicks(timestamp * TimeSpan.TicksPerSecond * timeBase.num / timeBase.den);
    }

    /// <summary>
    /// Converts a <see cref="TimeSpan"/> to a timestamp expressed in <paramref name="timeBase"/> units.
    /// </summary>
    public static long ToTimestampExact(this TimeSpan time, AVRational timeBase)
    {
        if (timeBase.num == 0)
            return 0;

        return time.Ticks * timeBase.den / (timeBase.num * TimeSpan.TicksPerSecond);
    }

    /// <summary> Decodes an FFmpeg error code into a human readable string. </summary>
    public static string AvErrorToString(int error)
    {
        const int bufferSize = 1024;
        byte* buffer = stackalloc byte[bufferSize];
        ffmpeg.av_strerror(error, buffer, bufferSize);
        return Marshal.PtrToStringUTF8((nint)buffer) ?? string.Empty;
    }

    /// <summary>
    /// Logs the hardware frames pool bound to a codec context. Comparing the <c>ctx</c> pointer of the decoder and
    /// the encoder tells whether the same pool is reused (no cross-device copy). Different pointers for a QSV encoder
    /// usually cause "Error submitting the frame for encoding".
    /// </summary>
    public static void LogHwFramesContext(ILogger logger, LogLevel logLevel, string role, AVBufferRef* framesRef)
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

    /// <summary> Normalizes deprecated JPEG pixel formats to their canonical variants. </summary>
    public static AVPixelFormat FixLegacyFormat(AVPixelFormat format) => format switch
    {
        AVPixelFormat.AV_PIX_FMT_YUVJ420P => AVPixelFormat.AV_PIX_FMT_YUV420P,
        AVPixelFormat.AV_PIX_FMT_YUVJ422P => AVPixelFormat.AV_PIX_FMT_YUV422P,
        AVPixelFormat.AV_PIX_FMT_YUVJ444P => AVPixelFormat.AV_PIX_FMT_YUV444P,
        AVPixelFormat.AV_PIX_FMT_YUVJ440P => AVPixelFormat.AV_PIX_FMT_YUV440P,
        _ => format,
    };
}
