using NtStreamer.Client.Core.Services;

namespace NtStreamer.Client.Core.Abstractions;

/// <summary>
/// Everything the navigation gives a page once, before its first activation: the navigation itself,
/// app-level notifications, the server the page was opened for (null for app pages) and the route
/// parameter (null for pages without one). A new cross-cutting dependency becomes a new field here,
/// not a new marker interface on <see cref="IPage"/>.
/// </summary>
public sealed record PageContext(
    INavigationService Navigation,
    INotificationCenter Notifications,
    ServerApi? Server,
    IRouteArgs? Args);
