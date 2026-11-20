using System.Collections.Generic;
using NtStreamer.Client.Core.Models;

namespace NtStreamer.Client.Core.Abstractions;

/// <summary>Source of the server list. Registered in DI by each platform head project.</summary>
public interface IServerStore
{
    /// <summary>
    /// True when the list cannot be changed by the user (browser: the app works only with the server
    /// it was loaded from).
    /// </summary>
    bool IsFixed { get; }

    IReadOnlyList<ServerInfo> Load();

    void Save(IReadOnlyList<ServerInfo> servers);
}
