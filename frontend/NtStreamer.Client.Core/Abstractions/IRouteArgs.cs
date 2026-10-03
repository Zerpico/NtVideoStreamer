namespace NtStreamer.Client.Core.Abstractions;

/// <summary>
/// Navigation parameter of a page. Only <see cref="ToRoute"/> is kept in the URL ("/channels/42"),
/// so after a browser reload or a direct link the parameter is restored from the route alone.
/// </summary>
public interface IRouteArgs
{
    /// <summary>Last URL segment of the page, e.g. the channel id. Escaped by the navigation.</summary>
    string ToRoute();
}

/// <inheritdoc cref="IRouteArgs"/>
public interface IRouteArgs<TSelf> : IRouteArgs
    where TSelf : class, IRouteArgs<TSelf>
{
    /// <summary>Restores the parameter from the URL segment. Null if the segment is not valid.</summary>
    static abstract TSelf? FromRoute(string route);
}
