using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using NtStreamer.Client.Core.Abstractions;

namespace NtStreamer.Client.Ui.ViewModels;

/// <summary>
/// Base for page view models. Pages stay alive while hidden, so background work (polling, SignalR,
/// timers) must run only while the page is shown: start it in <see cref="OnActivatedAsync"/> and
/// observe the token, it is cancelled when the user leaves the page or the page is disposed.
/// </summary>
public abstract partial class PageViewModel : ObservableObject, IPage
{
    private readonly SemaphoreSlim _activationGate = new(1, 1);

    private CancellationTokenSource? _active;
    private INavigationService? _navigation;
    private INotificationCenter? _notifications;
    private bool _initialized;
    private bool _disposed;

    /// <summary>True while the page is shown.</summary>
    public bool IsActive => _active is not null;

    /// <summary>Error of the last activation, if it failed.</summary>
    [ObservableProperty]
    public partial string? Error { get; protected set; }

    public bool HasError => !string.IsNullOrEmpty(Error);

    partial void OnErrorChanged(string? value) => OnPropertyChanged(nameof(HasError));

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

    void IPage.Initialize(PageContext context)
    {
        // Kept-alive pages are shown many times but initialized once.
        if (_initialized)
            return;

        _initialized = true;
        _navigation = context.Navigation;
        _notifications = context.Notifications;
        OnInitialize(context);
    }

    /// <summary>
    /// The navigation has attached <see cref="Navigation"/> and <see cref="Notifications"/>. Override to
    /// read the server or the parameter from <paramref name="context"/>; runs once, before the first activation.
    /// </summary>
    protected virtual void OnInitialize(PageContext context)
    {
    }

    /// <summary>
    /// Called each time the page is shown. Runs on the UI thread; awaits continue on the UI thread too.
    /// The token is cancelled when the page is left; cancellation exceptions are ignored.
    /// </summary>
    protected virtual Task OnActivatedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// Runs <paramref name="tick"/> every <paramref name="interval"/> until the page is left. Await it at the
    /// end of <see cref="OnActivatedAsync"/> with the activation token, after the first load.
    /// </summary>
    protected static async Task PollAsync(TimeSpan interval, Func<CancellationToken, Task> tick,
        CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(interval);
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken))
                await tick(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    /// <summary>Called when the page is left, after the activation token has been cancelled.</summary>
    protected virtual void OnDeactivated()
    {
    }

    /// <summary>Called once when the page is closed for good (not kept-alive page left, server removed).</summary>
    protected virtual void OnDisposed()
    {
    }

    void IPage.OnNavigatedTo() => Activate();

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
        if (_disposed)
            return;

        // Deactivate может прийти, пока OnActivatedAsync ещё выполняется (например, пользователь
        // сразу ушёл со страницы). Без гейта повторный OnNavigatedTo запустил бы второй
        // OnActivatedAsync параллельно первому.
        await _activationGate.WaitAsync();
        try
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
                if (_disposed || active.IsCancellationRequested)
                    return;

                Trace.TraceError($"{GetType().Name} activation failed: {e}");
                Error = e.Message;
            }
        }
        finally
        {
            _activationGate.Release();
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
public abstract class PageViewModel<TArgs> : PageViewModel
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
