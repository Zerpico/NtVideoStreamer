using System;
using System.Collections.Generic;
using NtStreamer.Client.Core.Abstractions;
using NtStreamer.Client.Core.Models;

namespace NtStreamer.Client.Browser;

/// <summary>A single server that cannot be changed: the server the app was loaded from.</summary>
internal sealed class FixedServerStore(ServerInfo server) : IServerStore
{
    public bool IsFixed => true;

    public IReadOnlyList<ServerInfo> Load() => [server];

    public void Save(IReadOnlyList<ServerInfo> servers) =>
        throw new NotSupportedException("The server list is fixed.");
}
