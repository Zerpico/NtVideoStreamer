namespace Frontend.Navigation;

/// <summary>A page and its parameter, as restored from a URL.</summary>
public readonly record struct PageRoute(PageDescriptor Page, IRouteArgs? Args);
