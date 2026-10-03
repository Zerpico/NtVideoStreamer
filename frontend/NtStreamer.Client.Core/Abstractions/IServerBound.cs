using NtStreamer.Client.Core.Services;

namespace NtStreamer.Client.Core.Abstractions;

/// <summary>Implemented by view models that work with a server. The navigation attaches the server before the page is shown.</summary>
public interface IServerBound
{
    void AttachServer(ServerApi api);
}
