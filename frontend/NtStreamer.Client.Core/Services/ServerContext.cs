using NtStreamer.Client.Core.Models;

namespace NtStreamer.Client.Core.Services;

/// <summary>
/// The server of the current DI scope. Server-scoped services (API client, ...) and server page
/// view models take it as a dependency to know which server to talk to.
/// </summary>
public sealed class ServerContext
{
    public ServerInfo Server { get; internal set; } = null!;
}
