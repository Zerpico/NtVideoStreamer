using Microsoft.AspNetCore.Components;

namespace NtStreamer.Client.Shared.Servers;

/// <summary>
/// Список серверов приложения. В Web в нём ровно один сервер (Origin), в приложениях -
/// сохранённые пользователем серверы.
/// </summary>
public sealed class ServerCatalog : IDisposable
{
    private readonly IServerStore _store;
    private readonly List<ServerSession> _servers;

    public ServerCatalog(IServerStore store)
    {
        _store = store;
        _servers = store.Load().Select(s => new ServerSession(s, IsMultiServer)).ToList();
    }

    /// <summary>Пользователь сам ведёт список серверов (Desktop, Android, Apple). В Web - false.</summary>
    public bool IsMultiServer => !_store.IsFixed;

    public IReadOnlyList<ServerSession> Servers => _servers;

    public event Action? Changed;

    /// <summary>
    /// Сервер по идентификатору из маршрута. В Web маршруты без идентификатора, и всегда
    /// возвращается единственный сервер.
    /// </summary>
    public ServerSession? Find(string? id)
    {
        if (!IsMultiServer)
            return id is null ? _servers.FirstOrDefault() : null;

        return id is null ? null : _servers.FirstOrDefault(s => s.Id == id);
    }

    /// <summary>Идентификатор сервера из текущего адреса (<c>/s/{id}/...</c>), если он есть.</summary>
    public ServerSession? FindByUri(NavigationManager navigation)
    {
        if (!IsMultiServer)
            return _servers.FirstOrDefault();

        var path = navigation.ToBaseRelativePath(navigation.Uri);
        var end = path.IndexOfAny(['?', '#']);
        if (end >= 0)
            path = path[..end];

        var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return segments is ["s", var id, ..] ? Find(Uri.UnescapeDataString(id)) : null;
    }

    public ServerSession Add(string name, Uri address)
    {
        EnsureEditable();

        var info = new ServerInfo(Guid.NewGuid().ToString("N")[..8], name, NormalizeAddress(address));
        var server = new ServerSession(info, IsMultiServer);
        _servers.Add(server);

        try
        {
            Save();
        }
        catch
        {
            _servers.Remove(server);
            server.Dispose();
            throw;
        }

        Changed?.Invoke();
        return server;
    }

    public void Remove(ServerSession server)
    {
        EnsureEditable();

        var index = _servers.IndexOf(server);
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

        server.Dispose();
        Changed?.Invoke();
    }

    /// <summary>Update a server's API address after its HTTP listener port changes.</summary>
    public void UpdateAddress(ServerSession server, Uri address)
    {
        var index = _servers.IndexOf(server);
        if (index < 0)
            throw new InvalidOperationException("The server does not belong to this catalog.");

        var previous = server.Info;
        var updated = previous with { Address = NormalizeAddress(address) };
        if (previous == updated)
            return;

        server.UpdateInfo(updated);
        if (!IsMultiServer)
        {
            // Web's sole server address exists only for this running app; its next launch uses the current origin/config.
            Changed?.Invoke();
            return;
        }

        try
        {
            Save();
        }
        catch
        {
            server.UpdateInfo(previous);
            throw;
        }

        Changed?.Invoke();
    }

    public void Dispose()
    {
        foreach (var server in _servers)
            server.Dispose();
    }

    /// <summary>Пути API относительные, поэтому адрес должен заканчиваться слешем.</summary>
    public static Uri NormalizeAddress(Uri address) =>
        address.AbsolutePath.EndsWith('/') ? address : new Uri(address.AbsoluteUri + "/");

    private void EnsureEditable()
    {
        if (!IsMultiServer)
            throw new InvalidOperationException("The server list cannot be changed on this platform.");
    }

    private void Save() => _store.Save(_servers.Select(s => s.Info).ToArray());
}
