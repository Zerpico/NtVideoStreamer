using NtStreamer.Client.Core.Abstractions;

namespace NtStreamer.Client.Core.Models.Navigation;

/// <summary>History entry: server pages remember the server they were opened for, pages with a parameter the parameter.</summary>
internal readonly record struct NavigationEntry(PageDescriptor Page, ServerSession? Server, IRouteArgs? Args)
{
    public string Path => RoutePath.Build(Page, Args);
}
