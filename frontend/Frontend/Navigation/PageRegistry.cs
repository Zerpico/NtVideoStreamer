using System;
using System.Collections.Generic;
using System.Linq;

namespace Frontend.Navigation;

public interface IPageRegistry
{
    IReadOnlyList<PageDescriptor> Pages { get; }

    PageDescriptor Root { get; }

    PageDescriptor? FindByKey(string key);

    PageDescriptor? FindByPath(string? path);
}

public sealed class PageRegistry : IPageRegistry
{
    public PageRegistry(IEnumerable<PageDescriptor> pages)
    {
        Pages = pages.ToArray();
        if (Pages.Count == 0)
            throw new InvalidOperationException("No pages registered. Use services.AddPages(...).");

        Root = Pages.FirstOrDefault(p => p.Path == "/") ?? Pages[0];
    }

    public IReadOnlyList<PageDescriptor> Pages { get; }

    public PageDescriptor Root { get; }

    public PageDescriptor? FindByKey(string key) =>
        Pages.FirstOrDefault(p => p.Key.Equals(key, StringComparison.OrdinalIgnoreCase));

    public PageDescriptor? FindByPath(string? path)
    {
        var normalized = NormalizePath(path);

        if (normalized == "/")
            return Root;

        // "/channels/abc" still resolves to the "/channels" page.
        return Pages.FirstOrDefault(p => p.Path != "/" &&
                                         (normalized.Equals(p.Path, StringComparison.OrdinalIgnoreCase) ||
                                          normalized.StartsWith(p.Path + "/", StringComparison.OrdinalIgnoreCase)));
    }

    public static string NormalizePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return "/";

        var end = path.IndexOfAny(['?', '#']);
        if (end >= 0)
            path = path[..end];

        path = path.Trim().TrimEnd('/');
        return path.StartsWith('/') ? path : "/" + path;
    }
}
