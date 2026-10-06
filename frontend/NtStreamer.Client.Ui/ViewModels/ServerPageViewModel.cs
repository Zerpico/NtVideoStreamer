using System;
using NtStreamer.Client.Core.Abstractions;
using NtStreamer.Client.Core.Models;
using NtStreamer.Client.Core.Services;

namespace NtStreamer.Client.Ui.ViewModels;

/// <summary>
/// Base for pages that show data of a server. <see cref="Api"/> points to the server the page was
/// opened for; it is attached by the navigation before the first activation, so it is not available
/// in the constructor (and in the XAML designer).
/// </summary>
public abstract class ServerPageViewModel : PageViewModel
{
    private ServerApi? _api;

    protected ServerApi Api => _api ?? throw new InvalidOperationException(
        $"{GetType().Name} is not attached to a server yet. Use Api in OnActivatedAsync, not in the constructor.");

    /// <summary>Server of this page; null until the page is shown for the first time.</summary>
    public ServerInfo? Server => _api?.Server;

    protected override void OnInitialize(PageContext context)
    {
        base.OnInitialize(context);
        _api ??= context.Server ?? throw new InvalidOperationException(
            $"{GetType().Name} is a server page but was opened without a server.");
        OnPropertyChanged(nameof(Server));
    }
}

/// <summary>
/// Server page opened with a parameter, e.g. a channel. A new instance is created for every navigation;
/// <see cref="Args"/> and <see cref="ServerPageViewModel.Api"/> are set before the first activation.
/// </summary>
public abstract class ServerPageViewModel<TArgs> : ServerPageViewModel
    where TArgs : class, IRouteArgs<TArgs>
{
    private TArgs? _args;

    protected TArgs Args => _args ?? throw new InvalidOperationException(
        $"{GetType().Name} has no parameter yet. Use Args in OnActivatedAsync, not in the constructor.");

    protected override void OnInitialize(PageContext context)
    {
        base.OnInitialize(context);
        _args ??= (TArgs)context.Args!;
    }
}

/// <summary>
/// Server master page with an optional parameter (the channel list). Kept alive; the navigation keeps the
/// instance and calls <see cref="OnRouteChanged"/> when the selection changes, including once before the
/// first activation. Move the selection with <c>Navigation.NavigateTo(PageKey, args)</c>.
/// </summary>
public abstract class ServerMasterPageViewModel<TArgs> : ServerPageViewModel, IReroutablePage
    where TArgs : class, IRouteArgs<TArgs>
{
    void IReroutablePage.OnRouteChanged(IRouteArgs? args) => OnRouteChanged(args as TArgs);

    /// <summary>The selection changed (null when nothing is selected). Runs on the UI thread.</summary>
    protected abstract void OnRouteChanged(TArgs? args);
}
