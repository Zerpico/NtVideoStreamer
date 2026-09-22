using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace NtStreamer.Core.Models;

/// <summary>
/// Нормализованный набор индексов треков, который клиент хочет получать в потоке доставки.
///
/// Набор неизменяемый, отсортированный и без дублей, поэтому «1,0» и «0,1» дают один и тот же
/// <see cref="Key"/> и делят один муксер в <c>MseMuxerRegistry</c>. Индексы треков стабильны
/// в течение жизни канала (<c>MediaChannel.InitializeTracks</c>), поэтому их можно безопасно
/// использовать как идентификатор набора.
/// </summary>
public sealed class TrackSelection : IEquatable<TrackSelection>
{
    private readonly int[] _indices;

    private TrackSelection(int[] sortedDistinct)
    {
        _indices = sortedDistinct;
        Key = string.Join(',', sortedDistinct);
    }

    /// <summary>Индексы треков по возрастанию, без дублей.</summary>
    public IReadOnlyList<int> Indices => _indices;

    /// <summary>Стабильный строковый ключ набора, например <c>"0,1"</c>.</summary>
    public string Key { get; }

    public int Count => _indices.Length;

    public bool Contains(int index) => Array.IndexOf(_indices, index) >= 0;

    /// <summary>Строит нормализованный набор из произвольной последовательности индексов.</summary>
    public static TrackSelection FromIndices(IEnumerable<int> indices)
    {
        ArgumentNullException.ThrowIfNull(indices);
        var normalized = indices.Where(i => i >= 0).Distinct().OrderBy(i => i).ToArray();
        return new TrackSelection(normalized);
    }

    /// <summary>Набор всех треков канала.</summary>
    public static TrackSelection All(IReadOnlyList<MediaTrack> tracks)
    {
        ArgumentNullException.ThrowIfNull(tracks);
        return FromIndices(tracks.Select(t => t.Index));
    }

    /// <summary>
    /// Разбирает список токенов через запятую в нормализованный набор. Токен — это:
    /// индекс трека (<c>"0"</c>), тип медиа (<c>video</c>/<c>audio</c>/<c>subtitle</c>) — раскрывается
    /// во ВСЕ треки этого типа, либо <c>all</c> — все треки канала.
    /// </summary>
    /// <param name="tracks">Треки канала, по которым проверяются индексы и типы.</param>
    public static bool TryParse(
        string? text,
        IReadOnlyList<MediaTrack> tracks,
        out TrackSelection selection,
        out string? error)
    {
        ArgumentNullException.ThrowIfNull(tracks);

        selection = FromIndices(Array.Empty<int>());
        error = null;

        if (string.IsNullOrWhiteSpace(text))
        {
            error = "Пустой список треков.";
            return false;
        }

        var selected = new HashSet<int>();
        foreach (var raw in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (string.Equals(raw, "all", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var track in tracks)
                    selected.Add(track.Index);
                continue;
            }

            if (TryParseMediaType(raw, out var type))
            {
                var matched = tracks.Where(t => t.MediaType == type).ToList();
                if (matched.Count == 0)
                {
                    error = $"На канале нет треков типа '{raw}'.";
                    return false;
                }

                foreach (var track in matched)
                    selected.Add(track.Index);
                continue;
            }

            if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var index))
            {
                if (tracks.All(t => t.Index != index))
                {
                    error = $"Трек с индексом {index} не найден.";
                    return false;
                }

                selected.Add(index);
                continue;
            }

            error = $"Неизвестный токен выбора треков '{raw}'.";
            return false;
        }

        if (selected.Count == 0)
        {
            error = "Не выбран ни один трек.";
            return false;
        }

        selection = FromIndices(selected);
        return true;
    }

    private static bool TryParseMediaType(string token, out MediaType type)
    {
        switch (token.ToLowerInvariant())
        {
            case "video": type = MediaType.Video; return true;
            case "audio": type = MediaType.Audio; return true;
            case "subtitle": type = MediaType.Subtitle; return true;
            default: type = MediaType.None; return false;
        }
    }

    public bool Equals(TrackSelection? other) =>
        other is not null && string.Equals(Key, other.Key, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is TrackSelection other && Equals(other);

    public override int GetHashCode() => Key.GetHashCode(StringComparison.Ordinal);

    public override string ToString() => Key;
}
