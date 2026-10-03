using System;
using System.Collections.Generic;
using System.Linq;

namespace Frontend.Navigation;

public interface IPageRegistry
{
    IReadOnlyList<PageDescriptor> Pages { get; }

    PageDescriptor Root { get; }

    /// <summary>First app page. Shown instead of server pages while no server is selected.</summary>
    PageDescriptor? NoServerPage { get; }

    PageDescriptor? FindByKey(string key);

    PageDescriptor? FindByViewModel(Type viewModelType);

    PageRoute? FindByPath(string? path);
}

public sealed class PageRegistry : IPageRegistry
{
    private readonly Dictionary<string, PageDescriptor> _byKey = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<Type, PageDescriptor> _byViewModel = new();

    public PageRegistry(IEnumerable<PageDescriptor> pages)
    {
        Pages = pages.ToArray();
        if (Pages.Count == 0)
            throw new InvalidOperationException("No pages registered. Use services.AddPages(...).");

        foreach (var page in Pages)
        {
            if (!_byKey.TryAdd(page.Key, page))
                throw new InvalidOperationException($"Page key '{page.Key}' is registered twice.");
            if (!_byViewModel.TryAdd(page.ViewModelType, page))
                throw new InvalidOperationException($"View model {page.ViewModelType.Name} is registered for two pages.");
        }

        foreach (var page in Pages.Where(p => p.ParentKey is not null && !_byKey.ContainsKey(p.ParentKey)))
            throw new InvalidOperationException($"Parent page '{page.ParentKey}' of '{page.Key}' is not registered.");

        Root = Pages.FirstOrDefault(p => p.Path == "/" && !p.HasArgs)
               ?? Pages.FirstOrDefault(p => !p.HasArgs)
               ?? throw new InvalidOperationException("At least one page without a parameter is required.");
        NoServerPage = Pages.FirstOrDefault(p => p.Scope == PageScope.App && !p.HasArgs);
    }

    public IReadOnlyList<PageDescriptor> Pages { get; }

    public PageDescriptor Root { get; }

    public PageDescriptor? NoServerPage { get; }

    public PageDescriptor? FindByKey(string key) => _byKey.GetValueOrDefault(key);

    public PageDescriptor? FindByViewModel(Type viewModelType) => _byViewModel.GetValueOrDefault(viewModelType);

    public PageRoute? FindByPath(string? path)
    {
        var normalized = RoutePath.Normalize(path);

        if (normalized == "/")
            return new PageRoute(Root, null);

        // "/channels" is the channel list, not the channel page registered on the same path.
        var exact = Pages.FirstOrDefault(p => !p.HasArgs && normalized.Equals(p.Path, StringComparison.OrdinalIgnoreCase));
        if (exact is not null)
            return new PageRoute(exact, null);

        // "/channels/42": a page with a parameter, the longest matching path wins.
        foreach (var page in Pages.Where(p => p.HasArgs).OrderByDescending(p => p.Path.Length))
        {
            var prefix = page.Path == "/" ? "/" : page.Path + "/";
            if (!normalized.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                continue;

            var route = normalized[prefix.Length..];
            if (route.Length == 0 || route.Contains('/'))
                continue;

            if (page.ParseArgs(Uri.UnescapeDataString(route)) is { } args)
                return new PageRoute(page, args);
        }

        // Unknown sub-paths ("/channels/abc/def", an invalid id) resolve to the closest page.
        var closest = Pages
            .Where(p => !p.HasArgs && p.Path != "/" && normalized.StartsWith(p.Path + "/", StringComparison.OrdinalIgnoreCase))
            .MaxBy(p => p.Path.Length);
        return closest is null ? null : new PageRoute(closest, null);
    }
}
