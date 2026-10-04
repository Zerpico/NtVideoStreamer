namespace NtStreamer.Client.Core.Helpers;

/// <summary>
/// Единый источник цветов сетевых серий (rx/tx) для графиков системных метрик - по образцу
/// <see cref="StagePalette"/>, чтобы цвета были закреплены за именем серии, а не по порядку появления.
/// </summary>
public static class NetworkPalette
{
    public static readonly IReadOnlyList<(string Series, string Color)> Series = new[]
    {
        ("received", "#13c2c2"),
        ("sent", "#fa8c16"),
    };

    public static string ColorOf(string series)
    {
        foreach (var (name, color) in Series)
            if (name == series)
                return color;
        return StagePalette.FallbackColor;
    }
}