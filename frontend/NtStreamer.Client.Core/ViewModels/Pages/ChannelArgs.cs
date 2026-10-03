using NtStreamer.Client.Core.Abstractions;
using NtStreamer.Client.Core.Models;

namespace NtStreamer.Client.Core.ViewModels.Pages;

/// <summary>
/// Parameter of the channel page. Only <see cref="Id"/> goes to the URL (/channels/{id});
/// <see cref="Preview"/> lets the page show the channel at once and is null after a reload or a direct link.
/// </summary>
public sealed record ChannelArgs(string Id, ChannelItem? Preview = null) : IRouteArgs<ChannelArgs>
{
    public string ToRoute() => Id;

    public static ChannelArgs? FromRoute(string route) => string.IsNullOrWhiteSpace(route) ? null : new ChannelArgs(route);
}
