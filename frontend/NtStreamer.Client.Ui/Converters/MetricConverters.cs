using System;
using System.Globalization;
using Avalonia.Data.Converters;
using NtStreamer.Client.Core.Helpers;

namespace NtStreamer.Client.Ui.Converters;

/// <summary>Форматирование метрик сервера в Human-readable вид (общие хелперы Core).</summary>
public sealed class BytesConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        long l => FormatHelpers.FormatBytes(l),
        int i => FormatHelpers.FormatBytes(i),
        double d => FormatHelpers.FormatBytes((long)d),
        _ => "-",
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class MhzConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is double d ? FormatHelpers.FormatMhz(d) : "-";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class UptimeConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is double seconds ? FormatHelpers.FormatUptime(seconds) : "-";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class BitrateConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is double bps ? FormatHelpers.FormatBitrate(bps) : "-";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>True, если число больше нуля (Count коллекции → видимость).</summary>
public sealed class PositiveConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var positive = value switch
        {
            int i => i > 0,
            long l => l > 0,
            double d => d > 0,
            _ => false,
        };
        return parameter as string == "inverse" ? !positive : positive;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class DurationMsConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value switch
        {
            long ms => FormatHelpers.FormatDuration(ms),
            int ms => FormatHelpers.FormatDuration(ms),
            _ => "-",
        };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}