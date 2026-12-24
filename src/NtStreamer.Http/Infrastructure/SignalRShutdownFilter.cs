using Microsoft.AspNetCore.SignalR;

namespace NtStreamer.Http.Infrastructure;

internal sealed class SignalRShutdownFilter : IHubFilter
{
    private readonly SignalRConnectionRegistry _connections;

    public SignalRShutdownFilter(SignalRConnectionRegistry connections) => _connections = connections;

    public async Task OnConnectedAsync(HubLifetimeContext context, Func<HubLifetimeContext, Task> next)
    {
        _connections.Add(context.Context);
        try
        {
            await next(context).ConfigureAwait(false);
        }
        catch
        {
            _connections.Remove(context.Context.ConnectionId);
            throw;
        }
    }

    public async Task OnDisconnectedAsync(
        HubLifetimeContext context,
        Exception? exception,
        Func<HubLifetimeContext, Exception?, Task> next)
    {
        try
        {
            await next(context, exception).ConfigureAwait(false);
        }
        finally
        {
            _connections.Remove(context.Context.ConnectionId);
        }
    }
}
