using System;
using NtStreamer.Client.Core.Abstractions;
using NtStreamer.Client.Core.Models;
using NtStreamer.Client.Core.Services;

namespace NtStreamer.Client.Core.ViewModels;

/// <summary>
/// Base for pages that show data of a server. <see cref="Api"/> points to the server the page was
/// opened for; it is attached by the navigation before the first activation, so it is not available
/// in the constructor (and in the XAML designer).
/// </summary>
public abstract class ServerPageViewModel : PageViewModel, IServerBound
{
    private ServerApi? _api;

    protected ServerApi Api => _api ?? throw new InvalidOperationException(
        $"{GetType().Name} is not attached to a server yet. Use Api in OnActivatedAsync, not in the constructor.");

    /// <summary>Server of this page; null until the page is shown for the first time.</summary>
    public ServerInfo? Server => _api?.Server;

    void IServerBound.AttachServer(ServerApi api)
    {
        if (_api is not null)
            return;

        _api = api;
        OnPropertyChanged(nameof(Server));
    }
}

/// <summary>
/// Server page opened with a parameter, e.g. a channel. A new instance is created for every navigation;
/// <see cref="Args"/> and <see cref="ServerPageViewModel.Api"/> are set before the first activation.
/// </summary>
public abstract class ServerPageViewModel<TArgs> : ServerPageViewModel, IRoutePage<TArgs>
    where TArgs : class, IRouteArgs<TArgs>
{
    private TArgs? _args;

    protected TArgs Args => _args ?? throw new InvalidOperationException(
        $"{GetType().Name} has no parameter yet. Use Args in OnActivatedAsync, not in the constructor.");

    void IRoutePage<TArgs>.SetArgs(TArgs args) => _args ??= args;
}
