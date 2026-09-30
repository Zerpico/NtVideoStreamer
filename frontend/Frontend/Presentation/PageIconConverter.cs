using System;
using System.Collections.Generic;
using System.Globalization;
using Avalonia.Data.Converters;
using FluentAvalonia.UI.Controls;
using Frontend.Navigation;

namespace Frontend.Presentation;

/// <summary>
/// Declarative page key → icon map for XAML:
/// <code>
/// &lt;pres:PageIconConverter x:Key="PageIcons"&gt;
///     &lt;ui:FASymbolIconSource x:Key="dashboard" Symbol="Home" /&gt;
/// &lt;/pres:PageIconConverter&gt;
/// </code>
/// Accepts a <see cref="PageDescriptor"/> or a page key.
/// </summary>
public sealed class PageIconConverter : Dictionary<string, FAIconSource>, IValueConverter
{
    public PageIconConverter() : base(StringComparer.OrdinalIgnoreCase)
    {
    }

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

        return key is not null && TryGetValue(key, out var icon) ? icon : Fallback;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
