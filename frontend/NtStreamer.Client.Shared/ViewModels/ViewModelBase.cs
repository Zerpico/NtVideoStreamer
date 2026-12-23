using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;

namespace NtStreamer.Client.Shared.ViewModels;

/// <summary>
/// База ViewModel. Живёт столько же, сколько её View (<see cref="Components.ViewBase{TViewModel}"/>):
/// активируется, когда View получила параметры, и деактивируется при смене аргумента или уходе со страницы.
/// Вся работа активации (запросы, подписки) отменяется и освобождается при деактивации.
/// </summary>
public abstract partial class ViewModelBase : ObservableObject, IDisposable, IAsyncDisposable
{
    private readonly List<IDisposable> _tracked = [];
    private readonly List<Action> _failedLoads = [];
    private Func<Action, Task>? _dispatcher;
    private CancellationTokenSource? _active;
    private int _generation;
    private int _pendingSteps;
    private bool _needsActivation = true;
    private bool _disposed;

    /// <summary>Идёт загрузка страницы: не завершились шаги, запущенные через <see cref="Load"/> и <see cref="BeginLoad"/>.</summary>
    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    /// <summary>Первая ошибка загрузки текущей активации.</summary>
    [ObservableProperty]
    public partial string? Error { get; private set; }

    public bool IsActive => _active is not null;

    internal bool NeedsActivation => _needsActivation && !_disposed;

    /// <summary>
    /// Поток UI. View передаёт сюда свой <c>InvokeAsync</c>: изменения внутри одного вызова дают одну перерисовку.
    /// </summary>
    internal void AttachDispatcher(Func<Action, Task> dispatcher) => _dispatcher = dispatcher;

    internal async Task ActivateAsync()
    {
        await DeactivateAsync();
        if (_disposed)
            return;

        _needsActivation = false;
        _active = new CancellationTokenSource();
        Error = null;
        await OnActivatedAsync(_active.Token);
    }

    internal async Task DeactivateAsync()
    {
        if (_active is null)
            return;

        _generation++;
        _active.Cancel();
        _active.Dispose();
        _active = null;

        foreach (var subscription in _tracked)
            subscription.Dispose();
        _tracked.Clear();

        _pendingSteps = 0;
        IsLoading = false;
        _failedLoads.Clear();

        await OnDeactivatedAsync();
    }

    /// <summary>Загрузить данные и подписаться. Шаги загрузки запускаются через <see cref="Load"/>.</summary>
    protected virtual Task OnActivatedAsync(CancellationToken ct) => Task.CompletedTask;

    /// <summary>Освободить данные активации. Подписки из <see cref="Track"/> к этому моменту уже сняты.</summary>
    protected virtual ValueTask OnDeactivatedAsync() => default;

    /// <summary>Аргумент ViewModel изменился: View перезапустит активацию после установки параметров.</summary>
    protected void ArgumentChanged() => _needsActivation = true;

    /// <summary>
    /// Шаг загрузки: запрос стартует сразу, результат применяется в потоке UI, как только пришёл,
    /// не дожидаясь остальных шагов. Ответ отменённой активации отбрасывается.
    /// </summary>
    protected void Load<T>(Func<CancellationToken, Task<T>> fetch, Action<T> apply)
    {
        var step = BeginLoad();
        _ = RunStepAsync(step, fetch, apply, _active!.Token);
    }

    /// <summary>
    /// Шаг загрузки, который завершается не запросом, а событием (первое сообщение подписки):
    /// вызовите <see cref="LoadStep.Complete"/>. До этого <see cref="IsLoading"/> остаётся true.
    /// </summary>
    protected LoadStep BeginLoad()
    {
        _pendingSteps++;
        IsLoading = true;
        return new LoadStep(this, _generation);
    }

    /// <summary>Подписка снимется при деактивации.</summary>
    protected void Track(IDisposable subscription)
    {
        if (_active is null)
        {
            subscription.Dispose();
            return;
        }

        _tracked.Add(subscription);
    }

    /// <summary>
    /// Применить изменения в потоке UI. Нужен для колбэков SignalR, они приходят из пула потоков.
    /// Изменения, пришедшие после деактивации, отбрасываются.
    /// </summary>
    protected void OnUi(Action update)
    {
        var generation = _generation;
        var dispatcher = _dispatcher;
        if (dispatcher is null)
            return;

        _ = dispatcher(() =>
        {
            if (generation == _generation && _active is not null)
                update();
        });
    }

    /// <summary>
    /// Повторить загрузки, которые не удались из-за связи. Вызывается после восстановления сервера
    /// в потоке UI; успешно загруженные данные и открытые формы при этом не сбрасываются.
    /// </summary>
    internal bool RetryFailedLoads()
    {
        if (_active is null || _failedLoads.Count == 0)
            return false;

        var retries = _failedLoads.ToArray();
        _failedLoads.Clear();
        Error = null;

        foreach (var retry in retries)
            retry();

        return true;
    }

    /// <summary>Загрузка не удалась. Серверные ViewModel используют это, чтобы не пропустить восстановление.</summary>
    protected virtual void OnLoadFailed()
    {
    }

    protected void ReportError(Exception exception) => Error ??= FormatError(exception);

    private static string FormatError(Exception exception) => exception switch
    {
        HttpRequestException { StatusCode: HttpStatusCode.Unauthorized } => "Требуется авторизация на сервере.",
        HttpRequestException { StatusCode: HttpStatusCode.Forbidden } => "Недостаточно прав для выполнения операции.",
        HttpRequestException { StatusCode: HttpStatusCode.NotFound } => "Запрошенные данные не найдены на сервере.",
        HttpRequestException { StatusCode: HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout } =>
            "Сервер временно недоступен. Попробуйте ещё раз чуть позже.",
        HttpRequestException { StatusCode: { } status } => $"Сервер вернул ошибку {(int)status}.",
        HttpRequestException or IOException => "Не удалось связаться с сервером. Проверьте подключение и попробуйте ещё раз.",
        TaskCanceledException or TimeoutException => "Сервер не ответил вовремя. Попробуйте ещё раз.",
        _ => exception.Message,
    };

    /// <summary>Колбэк привязан к создавшей его активации, а не ко времени получения ответа.</summary>
    protected Action<Action> CaptureUi()
    {
        var generation = _generation;
        return update =>
        {
            var dispatcher = _dispatcher;
            if (dispatcher is null)
                return;

            _ = dispatcher(() =>
            {
                if (generation == _generation && _active is not null)
                    update();
            });
        };
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _dispatcher = null;
        _ = DeactivateAsync();
        GC.SuppressFinalize(this);
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
            return;

        _disposed = true;
        _dispatcher = null;
        await DeactivateAsync();
        GC.SuppressFinalize(this);
    }

    private async Task RunStepAsync<T>(LoadStep step, Func<CancellationToken, Task<T>> fetch, Action<T> apply, CancellationToken ct)
    {
        var onUi = CaptureUi();
        try
        {
            var result = await fetch(ct);
            onUi(() =>
            {
                apply(result);
                step.Complete();
            });
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception e)
        {
            onUi(() =>
            {
                ReportError(e);
                _failedLoads.Add(() => Load(fetch, apply));
                OnLoadFailed();
                step.Complete();
            });
        }
    }

    private void CompleteStep(int generation)
    {
        if (generation != _generation || _pendingSteps == 0)
            return;

        if (--_pendingSteps == 0)
            IsLoading = false;
    }

    /// <summary>Незавершённый шаг загрузки. Повторный <see cref="Complete"/> ничего не делает.</summary>
    public sealed class LoadStep
    {
        private readonly ViewModelBase _owner;
        private readonly int _generation;
        private bool _completed;

        internal LoadStep(ViewModelBase owner, int generation)
        {
            _owner = owner;
            _generation = generation;
        }

        /// <summary>Вызывать в потоке UI (внутри <see cref="OnUi"/>).</summary>
        public void Complete()
        {
            if (_completed)
                return;

            _completed = true;
            _owner.CompleteStep(_generation);
        }
    }
}
