using System;
using System.Globalization;
using Avalonia.Data.Converters;
using NtStreamer.SDK.Models;

namespace NtStreamer.Client.Ui.Converters;

/// <summary>Соответствие типа трека стилевому классу <c>Border.track-badge</c> (см. AppStyles.axaml).</summary>
public static class TrackTypeVisual
{
    public static string ClassOf(MediaType type) => type switch
    {
        MediaType.Video => "video",
        MediaType.Audio => "audio",
        MediaType.Subtitle => "subtitle",
        _ => "other",
    };
}

/// <summary>
/// Enum-сравнение для условных классов XAML (<c>Classes.video="{Binding MediaType, ...}"</c>).
/// Параметр: <c>Video</c>, <c>Audio</c>, <c>Subtitle</c> или <c>Other</c> (всё, что не видео/аудио/субтитры).
/// </summary>
public sealed class MediaTypeEqualsConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not MediaType type)
            return false;

        return (parameter as string) switch
        {
            "Video" => type == MediaType.Video,
            "Audio" => type == MediaType.Audio,
            "Subtitle" => type == MediaType.Subtitle,
            _ => type is not (MediaType.Video or MediaType.Audio or MediaType.Subtitle),
        };
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
