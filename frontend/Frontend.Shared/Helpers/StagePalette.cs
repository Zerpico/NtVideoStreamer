using NtStreamer.SDK.Models;

namespace NtStreamer.Frontend.Shared.Helpers;

/// <summary>
/// Единый источник цветов стадий конвейера (source/decode/encode/channel). Используется и графиками
/// (мульти-серия по стадиям), и текстовыми подписями (заголовок пайплайна) — чтобы цвет стадии был
/// закреплён за её именем в одном месте, а не дублировался.
/// </summary>
public static class StagePalette
{
    /// <summary>Серия графика ↔ цвет. Ключ совпадает с именем серии (SeriesField) и порядком пайплайна.</summary>
    public static readonly IReadOnlyList<(string Series, string Color)> Stages = new[]
    {
        ("source", "#faad14"),
        ("decode", "#722ed1"),
        ("encode", "#13c2c2"),
        ("channel", "#1890ff"),
    };

    private const string Fallback = "#8c8c8c";

    /// <summary>Цвет по имени серии стадии (source/decode/encode/channel).</summary>
    public static string ColorOf(string series)
    {
        foreach (var (name, color) in Stages)
            if (name == series)
                return color;
        return Fallback;
    }

    /// <summary>Цвет по enum-стадии SDK.</summary>
    public static string ColorOf(MetricsStage stage) => ColorOf(SeriesName(stage));

    public static string SeriesName(MetricsStage stage) => stage switch
    {
        MetricsStage.Source => "source",
        MetricsStage.Decode => "decode",
        MetricsStage.Encode => "encode",
        MetricsStage.Channel => "channel",
        _ => "unknown"
    };

    /// <summary>
    /// JS-функция g2plot для окраски серий по имени: генерируется из <see cref="Stages"/>, чтобы
    /// цвета графика и подписей брались из одного места. Возвращает <c>(item) =&gt; color</c>.
    /// </summary>
    public static string BuildColorFunction()
    {
        var map = string.Join(", ", Stages.Select(s => $"{s.Series}: '{s.Color}'"));
        return "(item) => { const k = (item && item.series) ? item.series : item; " +
               $"return ({{ {map} }})[k] || '{Fallback}'; }}";
    }

    /// <summary>Построить JS-функцию цвета из произвольного списка (серия → цвет).</summary>
    public static string BuildColorFunction(IEnumerable<(string Series, string Color)> stages)
    {
        var list = stages.ToList();
        var map = string.Join(", ", list.Select(s => $"{s.Series}: '{s.Color}'"));
        return "(item) => { const k = (item && item.series) ? item.series : item; " +
               $"return ({{ {map} }})[k] || '{Fallback}'; }}";
    }
}
