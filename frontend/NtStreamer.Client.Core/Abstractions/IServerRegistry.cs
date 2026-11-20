using System;
using System.Collections.ObjectModel;
using NtStreamer.Client.Core.Models;

namespace NtStreamer.Client.Core.Abstractions;

public interface IServerRegistry
{
    /// <inheritdoc cref="IServerStore.IsFixed"/>
    bool IsFixed { get; }

    ReadOnlyObservableCollection<ServerSession> Servers { get; }

    ServerSession Add(string name, Uri address);

    /// <summary>Removes the server and disposes its scope together with its page view models.</summary>
    void Remove(ServerSession server);

    event EventHandler<ServerSession>? ServerAdded;

    /// <summary>Raised after the server has left <see cref="Servers"/> but before its scope is disposed.</summary>
    event EventHandler<ServerSession>? ServerRemoved;
}
