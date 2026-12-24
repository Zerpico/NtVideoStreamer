namespace NtStreamer.SDK.Realtime;

internal static class RealtimeHubUri
{
    public static Uri Resolve(Uri baseAddress, string route)
    {
        ArgumentNullException.ThrowIfNull(baseAddress);
        ArgumentException.ThrowIfNullOrWhiteSpace(route);

        string address = baseAddress.AbsoluteUri;
        if (!address.EndsWith('/'))
            address += "/";

        return new Uri(new Uri(address), route.TrimStart('/'));
    }
}
