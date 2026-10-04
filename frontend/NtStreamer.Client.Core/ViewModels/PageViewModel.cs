using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using NtStreamer.Client.Core.Abstractions;

namespace NtStreamer.Client.Core.ViewModels;

/// <summary>
/// Base for page view models. Pages stay alive while hidden, so background work (polling, SignalR,
/// timers) must run only while the page is shown: start it in <see cref="OnActivatedAsync"/> and
/// observe the token, it is cancelled when the user leaves the page or the page is disposed.
/// </summary>
public abstract partial class PageViewModel : ViewModelBase, IPage, INotificationsOwner
{
    /// <summary>
    /// Запрос подтверждения действия (обычно удаления): вью показывает диалог и вызывает
    /// <see cref="Accept"/> при согласии пользователя.
    /// </summary>
    public sealed record ConfirmRequest(string Title, string Message, string ConfirmText, Action Accept);

    private CancellationTokenSource? _active;
    private INavigationService? _navigation;
    private INotificationCenter? _notifications;
    private bool _disposed;

    /// <summary>True while the page is shown.</summary>
    public bool IsActive => _active is not null;

    /// <summary>Запрос на подтверждение; подписана вью (обычно на активной странице).</summary>
    public event EventHandler<ConfirmRequest>? ConfirmRequested;

    /// <summary>Error of the last activation, if it failed.</summary>
    [ObservableProperty]
    public partial string? Error { get; protected set; }

    /// <summary>Page header and browser tab title; null shows the title from the page registration.</summary>
    [ObservableProperty]
    public partial string? Title { get; protected set; }

    /// <summary>Navigation, e.g. to open another page. Available from the first activation, not in the constructor.</summary>
    protected INavigationService Navigation => _navigation ?? throw new InvalidOperationException(
        $"{GetType().Name} has not been shown yet. Use Navigation in OnActivatedAsync or in commands, not in the constructor.");

    /// <summary>
    /// App-level toast notifications. Attached by the navigation before the first activation, so it is
    /// not available in the constructor (and in the XAML designer).
    /// </summary>
    protected INotificationCenter Notifications => _notifications ?? throw new InvalidOperationException(
        $"{GetType().Name} has no notification center yet. Use Notifications in OnActivatedAsync or in commands, not in the constructor.");

    void INotificationsOwner.AttachNotifications(INotificationCenter notificationCenter) => _notifications ??= notificationCenter;

    /// <summary>Попросить вью показать диалог подтверждения (например, перед удалением).</summary>
    protected void RequestConfirmation(string title, string message, string confirmText, Action accept)
    {
        if (ConfirmRequested is { } handler)
            handler(this, new ConfirmRequest(title, message, confirmText, accept));
    }

    /// <summary>
    /// Called each time the page is shown. Runs on the UI thread; awaits continue on the UI thread too.
    /// The token is cancelled when the page is left; cancellation exceptions are ignored.
    /// </summary>
    protected virtual Task OnActivatedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>Called when the page is left, after the activation token has been cancelled.</summary>
    protected virtual void OnDeactivated()
    {
    }

    /// <summary>Called once when the page is closed for good (not kept-alive page left, server removed).</summary>
    protected virtual void OnDisposed()
    {
    }

    void IPage.OnNavigatedTo(INavigationService navigation)
    {
        _navigation = navigation;
        Activate();
    }

    void IPage.OnNavigatedFrom() => Deactivate();

    public void Dispose()
    {
        if (_disposed)
            return;

        Deactivate();
        _disposed = true;
        OnDisposed();
    }

    private async void Activate()
    {
        if (_disposed || _active is not null)
            return;

        var active = new CancellationTokenSource();
        _active = active;
        Error = null;
        OnPropertyChanged(nameof(IsActive));

        try
        {
            await OnActivatedAsync(active.Token);
        }
        catch (OperationCanceledException) when (active.IsCancellationRequested)
        {
        }
        catch (Exception e)
        {
            Trace.TraceError($"{GetType().Name} activation failed: {e}");
            Error = e.Message;
        }
    }

    private void Deactivate()
    {
        if (_active is not { } active)
            return;

        // Not disposed on purpose: work that is still finishing may touch the token.
        _active = null;
        active.Cancel();
        OnPropertyChanged(nameof(IsActive));
        OnDeactivated();
    }
}

/// <summary>
/// App page opened with a parameter. A new instance is created for every navigation; <see cref="Args"/>
/// is set before the first activation.
/// </summary>
public abstract class PageViewModel<TArgs> : PageViewModel, IRoutePage<TArgs>
    where TArgs : class, IRouteArgs<TArgs>
{
    private TArgs? _args;

    protected TArgs Args => _args ?? throw new InvalidOperationException(
        $"{GetType().Name} has no parameter yet. Use Args in OnActivatedAsync, not in the constructor.");

    void IRoutePage<TArgs>.SetArgs(TArgs args) => _args ??= args;
}
