using FFmpeg.AutoGen;

namespace NtStreamer.Codec.Demuxer.Helpers;

/// <summary>Extension-методы для математических типов (AVRational/TimeSpan).</summary>
public static class MathHelper
{
    public const ulong AvChLayoutMono = 4;
    public const ulong AvChLayoutStereo = 3;

    /// <summary>Переводит рациональное число в double.</summary>
    /// <param name="rational">AVRational для конвертации.</param>
    /// <returns>Значение double.</returns>
    public static double ToDouble(this AVRational rational)
        => rational.den == 0 ? 0 : Convert.ToDouble(rational.num) / Convert.ToDouble(rational.den);

    /// <summary>Переводит timestamp в единицах timeBase в TimeSpan.</summary>
    /// <param name="timestamp">Timestamp.</param>
    /// <param name="timeBase">Единица времени.</param>
    /// <returns>TimeSpan.</returns>
    public static TimeSpan ToTimeSpan(this long timestamp, AVRational timeBase)
    {
        var ts = Convert.ToDouble(timestamp);
        var tb = timeBase.ToDouble();

        return TimeSpan.FromMilliseconds(ts * tb * 1000);
    }

    /// <summary>Переводит номер кадра в TimeSpan.</summary>
    /// <param name="frameNumber">Номер кадра.</param>
    /// <param name="fps">Частота кадров потока.</param>
    /// <returns>TimeSpan.</returns>
    public static TimeSpan ToTimeSpan(this int frameNumber, double fps) => TimeSpan.FromMilliseconds(frameNumber * (1000 / fps));

    /// <summary>Переводит TimeSpan в номер кадра по заданному frame rate.</summary>
    /// <param name="time">Время.</param>
    /// <param name="framerate">Частота кадров потока.</param>
    /// <returns>Номер кадра.</returns>
    public static int ToFrameNumber(this TimeSpan time, AVRational framerate)
        => (int)(time.TotalSeconds * framerate.num / framerate.den);

    /// <summary>Переводит индекс кадра в timestamp в единицах timeBase.</summary>
    /// <param name="frameNumber">Номер кадра.</param>
    /// <param name="fps">Частота кадров потока.</param>
    /// <param name="timeBase">Time base потока.</param>
    /// <returns>Timestamp.</returns>
    public static long ToTimestamp(this int frameNumber, AVRational fps, AVRational timeBase)
    {
        long num = frameNumber * fps.den * timeBase.den;
        long den = fps.num * timeBase.num;
        return Convert.ToInt64(num / (double)den);
    }

    /// <summary>Переводит TimeSpan в timestamp в единицах timeBase.</summary>
    /// <param name="time">Время.</param>
    /// <param name="timeBase">Time base потока.</param>
    /// <returns>Timestamp.</returns>
    public static long ToTimestamp(this TimeSpan time, AVRational timeBase)
        => Convert.ToInt64(time.TotalSeconds * timeBase.den / timeBase.num);

    /// <summary>Ограничивает число диапазоном min..max.</summary>
    /// <param name="number">Значение.</param>
    /// <param name="min">Минимум.</param>
    /// <param name="max">Максимум.</param>
    /// <returns>Ограниченное значение.</returns>
    public static int Clamp(this int number, int min, int max)
    {
        if (number < min)
        {
            return min;
        }

        if (number > max)
        {
            return max;
        }

        return number;
    }

    /// <summary>
    /// Переводит timestamp в единицах timeBase в TimeSpan. Tick-точность, без плавающей точки.
    /// </summary>
    public static TimeSpan ToTimeSpanExact(this long timestamp, AVRational timeBase)
    {
        if (timeBase.den == 0)
            return TimeSpan.Zero;

        return TimeSpan.FromTicks(timestamp * TimeSpan.TicksPerSecond * timeBase.num / timeBase.den);
    }

    /// <summary>Переводит TimeSpan в timestamp в единицах timeBase.</summary>
    public static long ToTimestampExact(this TimeSpan time, AVRational timeBase)
    {
        if (timeBase.num == 0)
            return 0;

        return time.Ticks * timeBase.den / (timeBase.num * TimeSpan.TicksPerSecond);
    }
}