using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Microsoft.Extensions.DependencyInjection;

namespace Frontend.Presentation;

/// <summary>Maps a page view model type to its view type. Registered by PageRegistrationBuilder.</summary>
public sealed record PageViewMapping(Type ViewModelType, Type ViewType);

/// <summary>
/// Builds page views from DI by explicit view model → view mappings.
/// A view is created once per view model instance and reused on the next visits: re-creating
/// views (XAML loading, styling, layout) is the most expensive part of switching pages, especially in WASM.
/// </summary>
public sealed class PageViewTemplate(IEnumerable<PageViewMapping> mappings, IServiceProvider services) : IDataTemplate
{
    private readonly Dictionary<Type, Type> _views = mappings.ToDictionary(m => m.ViewModelType, m => m.ViewType);
    private readonly ConditionalWeakTable<object, Control> _cache = new();

    public bool Match(object? data) => data is not null && _views.ContainsKey(data.GetType());

    public Control? Build(object? param)
    {
        if (param is null || !_views.TryGetValue(param.GetType(), out var viewType))
            return null;

        // A cached view still attached to another host (e.g. after Android activity re-creation) can't be reused.
        if (_cache.TryGetValue(param, out var cached) && cached.Parent is null)
            return cached;

        var view = (Control)services.GetRequiredService(viewType);
        _cache.AddOrUpdate(param, view);
        return view;
    }
}
