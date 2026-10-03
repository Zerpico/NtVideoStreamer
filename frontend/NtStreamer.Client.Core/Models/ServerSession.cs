using System;
using Microsoft.Extensions.DependencyInjection;
using NtStreamer.Client.Core.Services;

namespace NtStreamer.Client.Core.Models;

/// <summary>
/// A registered server and its DI scope. Server-scoped services and server page view models live in
/// the scope: each server has its own instances, and they are disposed when the server is removed.
/// </summary>
public sealed class ServerSession
{
    private readonly IServiceScope _scope;

    internal ServerSession(ServerInfo info, IServiceScopeFactory scopes)
    {
        Info = info;
        _scope = scopes.CreateScope();
        _scope.ServiceProvider.GetRequiredService<ServerContext>().Server = info;
    }

    public ServerInfo Info { get; }

    public string Name => Info.Name;

    internal IServiceProvider Services => _scope.ServiceProvider;

    internal void Close() => _scope.Dispose();
}
