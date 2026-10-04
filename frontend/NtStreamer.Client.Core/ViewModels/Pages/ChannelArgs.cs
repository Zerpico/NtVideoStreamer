using NtStreamer.Client.Core.Abstractions;

namespace NtStreamer.Client.Core.ViewModels.Pages;

/// <summary>Параметр страницы канала: путь канала, он же идёт в URL (/channels/{path}).</summary>
public sealed record ChannelArgs(string Path) : IRouteArgs<ChannelArgs>
{
    public string ToRoute() => Path;

    public static ChannelArgs? FromRoute(string route) => string.IsNullOrWhiteSpace(route) ? null : new ChannelArgs(route);
}