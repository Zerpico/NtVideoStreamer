using System;
using System.Collections.ObjectModel;
using System.Linq;
using Microsoft.Extensions.DependencyInjection;
using NtStreamer.Client.Core.Abstractions;
using NtStreamer.Client.Core.Models;

namespace NtStreamer.Client.Core.Services;

public sealed class ServerRegistry : IServerRegistry
{
    private readonly IServerStore _store;
    private readonly IServiceScopeFactory _scopes;
    private readonly ObservableCollection<ServerSession> _servers;

    public ServerRegistry(IServerStore store, IServiceScopeFactory scopes)
    {
        _store = store;
        _scopes = scopes;
        _servers = new ObservableCollection<ServerSession>(store.Load().Select(s => new ServerSession(s, scopes)));
        Servers = new ReadOnlyObservableCollection<ServerSession>(_servers);
    }

    public bool IsFixed => _store.IsFixed;

    public ReadOnlyObservableCollection<ServerSession> Servers { get; }

    public event EventHandler<ServerSession>? ServerAdded;

    public event EventHandler<ServerSession>? ServerRemoved;

    public ServerSession Add(string name, Uri address)
    {
        EnsureEditable();

        var server = new ServerSession(new ServerInfo(Guid.NewGuid().ToString("N"), name, address), _scopes);
        _servers.Add(server);
        Save();
        ServerAdded?.Invoke(this, server);
        return server;
    }

    public void Remove(ServerSession server)
    {
        EnsureEditable();

        if (!_servers.Remove(server))
            return;

        Save();
        ServerRemoved?.Invoke(this, server);
        server.Close();
    }

    private void EnsureEditable()
    {
        if (IsFixed)
            throw new InvalidOperationException("The server list cannot be changed on this platform.");
    }

    private void Save() => _store.Save(_servers.Select(s => s.Info).ToArray());
}
