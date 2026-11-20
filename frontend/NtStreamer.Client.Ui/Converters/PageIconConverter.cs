using System;
using System.Collections.Generic;
using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Metadata;
using FluentAvalonia.UI.Controls;
using NtStreamer.Client.Core.Models.Navigation;

namespace NtStreamer.Client.Ui.Converters;

/// <summary>Icon of the menu item of a page.</summary>
public sealed class PageIcon
{
    /// <summary>Page key, e.g. <c>DashboardViewModel.PageKey</c>.</summary>
    public string Key { get; set; } = "";

    [Content]
    public FAIconSource? Icon { get; set; }
}

/// <summary>
/// Declarative page key to icon map for XAML:
/// <code>
/// &lt;conv:PageIconConverter x:Key="PageIcons"&gt;
///     &lt;conv:PageIcon Key="{x:Static pages:DashboardViewModel.PageKey}"&gt;
///         &lt;ui:FASymbolIconSource Symbol="Home" /&gt;
///     &lt;/conv:PageIcon&gt;
/// &lt;/conv:PageIconConverter&gt;
/// </code>
/// Accepts a <see cref="PageDescriptor"/> or a page key.
/// </summary>
public sealed class PageIconConverter : IValueConverter
{
    private Dictionary<string, FAIconSource?>? _byKey;

    [Content]
    public List<PageIcon> Icons { get; } = [];

    /// <summary>Icon for pages that have no entry in the map.</summary>
    public FAIconSource? Fallback { get; set; }

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var key = value switch
        {
            PageDescriptor page => page.Key,
            string s => s,
            _ => null,
        };

        return key is not null && GetMap().TryGetValue(key, out var icon) ? icon ?? Fallback : Fallback;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();

    // Built on the first use: the XAML loader fills Icons after the converter is constructed.
    private Dictionary<string, FAIconSource?> GetMap()
    {
        if (_byKey is null)
        {
            _byKey = new Dictionary<string, FAIconSource?>(StringComparer.OrdinalIgnoreCase);
            foreach (var icon in Icons)
                _byKey[icon.Key] = icon.Icon;
        }

        return _byKey;
    }
}
