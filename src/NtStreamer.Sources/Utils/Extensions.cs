using System.ComponentModel;
using System.Runtime.CompilerServices;
using FFmpeg.AutoGen;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Models;

namespace NtStreamer.Sources.FFmpegUtils;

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
}


