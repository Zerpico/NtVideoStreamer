using NtStreamer.Core.Models;
using NtStreamer.Core.Models.Devices;

namespace NtStreamer.Devices;

/// <summary>
/// Один нативный режим так, как его перечисляет драйвер: каждая частота - отдельная запись.
/// </summary>
internal readonly record struct VideoMode(int Width, int Height, VideoFormat Format, FrameRate FrameRate);

/// <summary>
/// Сводит нативные режимы к виду для API: один элемент на (ширина, высота, формат) со всеми частотами.
/// </summary>
internal static class CapabilityGrouping
{
    public static IReadOnlyList<VideoCapability> GroupVideo(IEnumerable<VideoMode> modes)
    {
        return modes
            .Where(m => m.Width > 0 && m.Height > 0)
            .GroupBy(m => (m.Width, m.Height, m.Format))
            .Select(g =>
            {
                var rates = g
                    .Select(m => Reduce(m.FrameRate))
                    .Where(r => r.Numerator > 0 && r.Denominator > 0)
                    .Distinct()
                    .OrderByDescending(r => r.Value)
                    .ToList();
                return new VideoCapability(g.Key.Width, g.Key.Height, g.Key.Format, rates);
            })
            .OrderByDescending(c => (long)c.Width * c.Height)
            .ThenByDescending(c => c.Width)
            .ThenBy(c => c.Format.Kind == VideoFormatKind.Compressed ? 0 : 1)
            .ThenBy(c => c.Format.Codec)
            .ThenBy(c => c.Format.PixelFormat)
            .ToList();
    }

    public static IReadOnlyList<AudioCapability> GroupAudio(IEnumerable<AudioCapability> modes)
    {
        return modes
            .Where(m => !m.SampleRate.IsEmpty && m.Channels > 0)
            .Distinct()
            .OrderByDescending(m => m.SampleRate)
            .ThenByDescending(m => m.Channels)
            .ThenBy(m => m.Codec)
            .ToList();
    }

    /// <summary>
    /// Индекс нативного режима под запрос снимка; -1 - подходящего нет. Незаданные поля запроса
    /// не ограничивают выбор: из JPEG-совместимых режимов берётся самый большой кадр,
    /// при равенстве - MJPEG, затем режим с большей частотой.
    /// </summary>
    public static int PickMode(IReadOnlyList<VideoMode> modes, VideoModeRequest request)
    {
        int best = -1;
        for (int i = 0; i < modes.Count; i++)
        {
            var m = modes[i];
            if ((request.Width is { } w && m.Width != w)
                || (request.Height is { } h && m.Height != h)
                || (request.Format is { } f && m.Format != f)
                || !SupportsSnapshot(m))
            {
                continue;
            }

            if (best < 0 || Compare(m, modes[best]) > 0)
            {
                best = i;
            }
        }

        return best;

        static int Compare(VideoMode a, VideoMode b)
        {
            int c = ((long)a.Width * a.Height).CompareTo((long)b.Width * b.Height);
            if (c != 0)
            {
                return c;
            }

            c = (a.Format.Codec == CodecType.MJPEG).CompareTo(b.Format.Codec == CodecType.MJPEG);
            return c != 0 ? c : a.FrameRate.Value.CompareTo(b.FrameRate.Value);
        }
    }

    internal static bool SupportsSnapshot(VideoMode mode) => mode.Width >= 2 && mode.Height >= 2
        && (mode.Format.Codec == CodecType.MJPEG || mode.Format.PixelFormat is not null);

    /// <summary>60/2 и 30/1 - одна и та же частота.</summary>
    internal static FrameRate Reduce(FrameRate rate)
    {
        if (rate.Numerator <= 0 || rate.Denominator <= 0)
        {
            return rate;
        }

        int gcd = Gcd(rate.Numerator, rate.Denominator);
        return new FrameRate(rate.Numerator / gcd, rate.Denominator / gcd);
    }

    private static int Gcd(int a, int b)
    {
        while (b != 0)
        {
            (a, b) = (b, a % b);
        }

        return a;
    }
}
