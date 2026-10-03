using System;
using System.Net.Http;
using System.Text.Json;
using Microsoft.Extensions.Options;
using NtStreamer.Client.Core.Models;
using NtStreamer.SDK;

namespace NtStreamer.Client.Core.Services;

/// <summary>
/// Connection to the server of the current DI scope (Scoped): each server has its own client,
/// disposed together with the server scope.
/// </summary>
public sealed class ServerApi : IDisposable
{
    public ServerApi(ServerContext context, IOptions<JsonSerializerOptions> jsonOptions)
    {
        Server = context.Server;

        // Without the trailing slash relative URIs would replace the last segment of the address.
        var address = Server.Address.AbsoluteUri;
        BaseAddress = new Uri(address.EndsWith('/') ? address : address + "/");
        Http = new HttpClient { BaseAddress = BaseAddress };
        Client = new NtStreamerClient(Http, jsonOptions);
    }

    public INtStreamerClient Client { get; }

    public ServerInfo Server { get; }

    public Uri BaseAddress { get; }

    /// <summary>Client with <see cref="BaseAddress"/> set: use relative paths, e.g. <c>Http.GetFromJsonAsync&lt;T&gt;("api/channels", ct)</c>.</summary>
    public HttpClient Http { get; }

    /// <summary>Absolute URI on this server, e.g. for a SignalR hub: <c>GetUri("hubs/channels")</c>.</summary>
    public Uri GetUri(string relativePath) => new(BaseAddress, relativePath.TrimStart('/'));

    public void Dispose() => Http.Dispose();
}
