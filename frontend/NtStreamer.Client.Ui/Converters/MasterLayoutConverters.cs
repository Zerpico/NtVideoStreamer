using System;
using System.Collections.Generic;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;

namespace NtStreamer.Client.Ui.Converters;

/// <summary>
/// Ширина колонки мастер-детали из [IsSinglePane, HasSelection]. Параметр "list" или "detail" выбирает колонку.
/// Двухколоночный режим: список - фиксированная ширина, деталь - остаток. Одноколоночный (телефонный):
/// одна колонка занимает всё, другая схлопывается в 0 (её содержимое к тому же скрыто).
/// </summary>
public sealed class MasterColumnWidthConverter : IMultiValueConverter
{
    /// <summary>Ширина колонки списка в двухколоночном режиме.</summary>
    public double ListWidth { get; set; } = 320;

    public object Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        var singlePane = values is [bool s, ..] && s;
        var hasSelection = values is [_, bool h, ..] && h;
        var isList = parameter as string == "list";

        if (!singlePane)
        {
            return isList ? new GridLength(ListWidth) : new GridLength(1, GridUnitType.Star);
        }

        // Одна колонка: показываем деталь при выборе, иначе список; вторая колонка схлопнута.
        var visible = isList ? !hasSelection : hasSelection;
        return visible ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
    }
}
