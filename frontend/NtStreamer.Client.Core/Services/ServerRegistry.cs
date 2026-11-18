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

        try
        {
            Save();
        }
        catch
        {
            _servers.Remove(server);
            throw;
        }

        ServerAdded?.Invoke(this, server);
        return server;
    }

    public void Remove(ServerSession server)
    {
        EnsureEditable();

        int index = _servers.IndexOf(server);
        if (index < 0)
            return;

        _servers.RemoveAt(index);

        try
        {
            Save();
        }
        catch
        {
            // Возвращаем на прежнее место: иначе сервер исчез из UI, но остался на диске.
            _servers.Insert(index, server);
            throw;
        }

        try
        {
            ServerRemoved?.Invoke(this, server);
        }
        finally
        {
            server.Close();
        }
    }

    private void EnsureEditable()
    {
        if (IsFixed)
            throw new InvalidOperationException("The server list cannot be changed on this platform.");
    }

    private void Save() => _store.Save(_servers.Select(s => s.Info).ToArray());
}
