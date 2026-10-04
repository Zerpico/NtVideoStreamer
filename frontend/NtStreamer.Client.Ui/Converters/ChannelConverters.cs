using System;
using System.Globalization;
using Avalonia.Data.Converters;
using NtStreamer.Client.Core.Helpers;
using NtStreamer.SDK.Models;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Client.Ui.Converters;

/// <summary>Подпись кодека трека (CodecType → человекочитаемое имя).</summary>
public sealed class CodecNameConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is CodecType codec ? CodecDisplay.GetName(codec) : "-";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Подпись типа трека.</summary>
public sealed class MediaTypeLabelConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is MediaType type
            ? type switch
            {
                MediaType.Video => "Видео",
                MediaType.Audio => "Аудио",
                MediaType.Subtitle => "Субтитры",
                _ => "Прочее",
            }
            : "-";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Параметры трека: разрешение и fps у видео, частота и каналы у аудио.</summary>
public sealed class TrackDetailsConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value switch
        {
            VideoTrackInfoResponse video => $"{video.Width}×{video.Height} @ {video.FrameRate:0.##} fps",
            AudioTrackInfoResponse audio => $"{audio.SampleRate} Гц · {audio.Channels} канал(а)",
            TrackInfoResponse generic => generic.SdpCodecName,
            _ => "-",
        };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
