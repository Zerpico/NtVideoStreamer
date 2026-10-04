using System;
using System.Collections.Generic;
using System.Linq;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Client.Ui.Charts;

/// <summary>
/// Единый источник hex-цветов для графиков (LiveCharts/Skia) и code-behind. Цвета, которые нужны
/// в XAML, заданы кистями в Themes/AppStyles.axaml; значения совпадают.
/// </summary>
public static class AppPalette
{
    public const string Info = "#1890ff";
    public const string Success = "#52c41a";
    public const string Danger = "#cc0000";
    public const string Warning = "#faad14";
    public const string Purple = "#722ed1";
    public const string Cyan = "#13c2c2";
    public const string Orange = "#fa8c16";
    public const string Pink = "#eb2f96";
    public const string Gray = "#8c8c8c";
}

/// <summary>
/// Цвета стадий конвейера (source/decode/encode/channel). Ключ серии совпадает с именем,
/// которое строит Core (MetricsHistory): <c>MetricsStage.ToString().ToLowerInvariant()</c>.
/// </summary>
public static class StagePalette
{
    public static readonly IReadOnlyList<(string Series, string Color)> Stages = new[]
    {
        ("source", AppPalette.Warning),
        ("decode", AppPalette.Purple),
        ("encode", AppPalette.Cyan),
        ("channel", AppPalette.Info),
    };

    /// <summary>Цвет по умолчанию для неизвестных серий (общий для палитр).</summary>
    public const string FallbackColor = AppPalette.Gray;

    public static string ColorOf(string series)
    {
        foreach (var (name, color) in Stages)
            if (name == series)
                return color;
        return FallbackColor;
    }
}

/// <summary>Цвета и подписи логических движков GPU (серия = движок).</summary>
public static class GpuPalette
{
    /// <summary>Цвет памяти GPU (полоса заполнения).</summary>
    public const string MemoryColor = AppPalette.Info;

    /// <summary>Серия графика ↔ цвет. Ключ совпадает с именем серии.</summary>
    public static readonly IReadOnlyList<(string Series, string Color)> Engines = new[]
    {
        ("general", AppPalette.Info),
        ("encode", AppPalette.Cyan),
        ("decode", AppPalette.Purple),
        ("copy", AppPalette.Warning),
        ("compute", AppPalette.Pink),
        ("video_processing", AppPalette.Success),
    };

    // Порядок отображения движков (как в диспетчере задач / GetGpuInfo).
    private static readonly string[] EngineOrder =
    {
        "general", "encode", "decode", "video_processing", "copy", "compute",
    };

    /// <summary>Короткое имя движка для UI (3D / ENC / DEC / ...).</summary>
    public static string DisplayName(string engine) => engine switch
    {
        "general" => "3D",
        "encode" => "ENC",
        "decode" => "DEC",
        "copy" => "CPY",
        "compute" => "CMP",
        "video_processing" => "VPP",
        _ => engine,
    };

    /// <summary>Цвет движка по имени серии (fallback - серый).</summary>
    public static string ColorOf(string engine)
    {
        foreach (var (series, color) in Engines)
            if (series == engine)
                return color;
        return StagePalette.FallbackColor;
    }

    /// <summary>Упорядочить движки GPU для отображения (заданный порядок, неизвестные - в конец).</summary>
    public static IReadOnlyList<GpuEngineUsageResponse> Sort(IEnumerable<GpuEngineUsageResponse> usage) =>
        usage.OrderBy(u => Order(u.Engine.ToString())).ToList();

    private static int Order(string engine)
    {
        var index = Array.IndexOf(EngineOrder, engine);
        return index < 0 ? int.MaxValue : index;
    }
}

/// <summary>Цвета сетевых серий (rx/tx) для графиков системных метрик.</summary>
public static class NetworkPalette
{
    public static readonly IReadOnlyList<(string Series, string Color)> Series = new[]
    {
        ("received", AppPalette.Cyan),
        ("sent", AppPalette.Orange),
    };

    public static string ColorOf(string series)
    {
        foreach (var (name, color) in Series)
            if (name == series)
                return color;
        return StagePalette.FallbackColor;
    }
}
