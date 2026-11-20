using System;
using NtStreamer.Client.Core.Abstractions;

namespace NtStreamer.Client.Core.Models.Navigation;

/// <summary>URL paths of pages: "/channels" or, with a parameter, "/channels/42".</summary>
public static class RoutePath
{
    public static string Build(PageDescriptor page, IRouteArgs? args)
    {
        if (args is null)
            return page.Path;

        var segment = Uri.EscapeDataString(args.ToRoute());
        return page.Path == "/" ? "/" + segment : page.Path + "/" + segment;
    }

    /// <summary>Drops the query, the fragment and the trailing slash; adds the leading slash.</summary>
    public static string Normalize(string? path)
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
