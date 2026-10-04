using System;
using System.Globalization;
using Avalonia.Data.Converters;
using FluentAvalonia.UI.Controls;
using NtStreamer.Client.Core.Models;

namespace NtStreamer.Client.Ui.Converters;

/// <summary>Icon of a toast: notification level -> FluentAvalonia symbol.</summary>
public sealed class LevelIconConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value switch
        {
            NotificationLevel.Success => FASymbol.Accept,
            NotificationLevel.Warning => FASymbol.Alert,
            NotificationLevel.Error => FASymbol.Cancel,
            _ => FASymbol.Important,
        };
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}