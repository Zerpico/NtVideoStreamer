namespace NtStreamer.Core.Configuration;

/// <summary>
/// Сводит намерение <see cref="VideoTranscodeConfig"/> к пикселям по фактическим размерам источника;
/// значения сторон читаются как в <c>scale</c> у ffmpeg.</summary>
/// <remarks>
/// Границы свои, а не контрактные: сюда доходит и то, что валидация не отбраковала (v1 её не знает).
/// Неясное намерение даёт размер источника, но не ноль: заголовки объявляют размер один раз.</remarks>
public static class VideoSizeResolver
{
    private const int MinSize = 2;
    private const int MaxSize = 8192;

    /// <summary>Целевой размер кадра.</summary>
    public static (int Width, int Height) Resolve(
        int sourceWidth, int sourceHeight, VideoTranscodeConfig config)
    {
        double? width = config.Width;
        double? height = config.Height;

        // -1 с обеих сторон - входной размер, так же трактует ffmpeg.
        if (width is < 0 && height is < 0)
        {
            return (sourceWidth, sourceHeight);
        }

        if (width is < 0)
        {
            int byHeight = Side(height, sourceHeight);
            return (Ratio(sourceWidth, sourceHeight, byHeight), byHeight);
        }

        if (height is < 0)
        {
            int byWidth = Side(width, sourceWidth);
            return (byWidth, Ratio(sourceHeight, sourceWidth, byWidth));
        }

        return (Side(width, sourceWidth), Side(height, sourceHeight));
    }

    /// <summary>Пусто или 0 - источник; 0..1 - доля источника; больше 1 - пиксели.</summary>
    private static int Side(double? value, int source) => value switch
    {
        null or 0 => source,
        <= 1 => Even(source * value.Value),
        _ => Even(value.Value)
    };

    /// <summary>Сторона по пропорции второй; в пустом источнике пропорции нет - остаётся её размер.</summary>
    private static int Ratio(int source, int sourceOther, int targetOther) =>
        source > 0 && sourceOther > 0 ? Even(source * targetOther / (double)sourceOther) : source;

    /// <summary>Вниз до чётного: на нечётной стороне контекст 4:2:0 не открывается.</summary>
    private static int Even(double pixels)
    {
        double bounded = double.IsFinite(pixels) ? Math.Clamp(pixels, MinSize, MaxSize) : MinSize;
        return (int)Math.Round(bounded) & ~1;
    }
}
