using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Frontend.Shared.Helpers;

/// <summary>
/// Цвета и подписи логических движков GPU. Единое место для графиков загрузки GPU
/// (серия = движок), чтобы цвет движка не дублировался по странице.
/// </summary>
public static class GpuPalette
{
    /// <summary>Цвет памяти GPU (полоса заполнения).</summary>
    public const string MemoryColor = "#1890ff";

    /// <summary>Серия графика ↔ цвет. Ключ совпадает с именем серии (SeriesField).</summary>
    public static readonly IReadOnlyList<(string Series, string Color)> Engines = new[]
    {
        ("general", "#1890ff"),
        ("encode", "#13c2c2"),
        ("decode", "#722ed1"),
        ("copy", "#faad14"),
        ("compute", "#eb2f96"),
        ("video_processing", "#52c41a"),
    };

    /// <summary>Порядок отображения движков (как в диспетчере задач / GetGpuInfo).</summary>
    private static readonly string[] EngineOrder =
    {
        "general", "encode", "decode", "video_processing", "copy", "compute",
    };

    /// <summary>Короткое имя движка для UI (3D / ENC / DEC / …).</summary>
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

    /// <summary>Человекочитаемая расшифровка движка (для подсказки).</summary>
    public static string Description(string engine) => engine switch
    {
        "general" => "3D / графика общего назначения",
        "encode" => "аппаратное кодирование",
        "decode" => "аппаратное декодирование",
        "copy" => "копирование / перенос (DMA)",
        "compute" => "вычисления общего назначения",
        "video_processing" => "видеообработка",
        _ => engine,
    };

    /// <summary>Цвет движка по имени серии (fallback — серый).</summary>
    public static string ColorOf(string engine)
    {
        foreach (var (series, color) in Engines)
            if (series == engine)
                return color;
        return "#8c8c8c";
    }

    /// <summary>Упорядочить движки GPU для отображения (заданный порядок, неизвестные — в конец).</summary>
    public static IReadOnlyList<GpuEngineUsageResponse> Sort(IEnumerable<GpuEngineUsageResponse> usage) =>
        usage.OrderBy(u => Order(u.Engine.ToString())).ToList();

    private static int Order(string engine)
    {
        var index = Array.IndexOf(EngineOrder, engine);
        return index < 0 ? int.MaxValue : index;
    }

    /// <summary>JS-функция g2plot для окраски серий-движков по имени.</summary>
    public static string BuildColorFunction() => StagePalette.BuildColorFunction(Engines);
}
