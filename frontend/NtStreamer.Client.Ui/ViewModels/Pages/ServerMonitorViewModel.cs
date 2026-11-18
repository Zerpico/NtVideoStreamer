using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NtStreamer.Client.Core.Abstractions;
using NtStreamer.Client.Core.Models.Metrics;
using NtStreamer.Client.Ui.Services;
using NtStreamer.SDK.Models.Responses;
using NtStreamer.SDK.Realtime;

namespace NtStreamer.Client.Ui.ViewModels.Pages;

/// <summary>
/// Монитор сервера: системные метрики машины/процесса/сети/GPU и история за скользящее окно.
/// Пауза снимает SignalR-подписку, возобновление получает новый initial snapshot.
/// </summary>
public sealed partial class ServerMonitorViewModel : ServerPageViewModel
{
    public const string PageKey = "server-monitor";

    private static readonly TimeSpan MetricsInterval = TimeSpan.FromSeconds(2);

    private readonly IUiDispatcher _ui;
    private IDisposable? _subscription;
    private CancellationTokenSource? _oneShotCancellation;
    private CancellationToken _activationToken;
    private int _subscriptionGeneration;

    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    [ObservableProperty]
    public partial bool IsRefreshing { get; private set; }

    /// <summary>Пауза получения снимков и накопления истории.</summary>
    [ObservableProperty]
    public partial bool IsPaused { get; private set; }

    [ObservableProperty]
    public partial SystemMetricsResponse? Metrics { get; private set; }

    /// <summary>История системных метрик для графиков страницы.</summary>
    public SystemMetricsHistory History { get; } = new(30);

    [ObservableProperty]
    public partial IReadOnlyList<ChartPoint> MachineCpuPoints { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<ChartPoint> MachineMemoryPoints { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<ChartPoint> ProcessCpuPoints { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<ChartPoint> ProcessMemoryPoints { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<ChartPoint> NetworkPoints { get; private set; } = [];

    /// <summary>Видеокарты сервера; строки сохраняются между обновлениями.</summary>
    public ObservableCollection<GpuRow> GpuRows { get; } = new();

    private string _gpuSignature = "";

    public ServerMonitorViewModel() : this(new AvaloniaUiDispatcher())
    {
    }

    public ServerMonitorViewModel(IUiDispatcher ui) => _ui = ui;

    [RelayCommand]
    private async Task TogglePauseAsync()
    {
        IsPaused = !IsPaused;
        if (IsPaused)
        {
            StopSubscription();
            IsRefreshing = false;
            return;
        }

        if (IsActive)
            await StartSubscriptionAsync(isExplicit: false, oneShot: false);
    }

    [RelayCommand]
    private Task RefreshAsync() => StartSubscriptionAsync(isExplicit: true, oneShot: IsPaused);

    protected override async Task OnActivatedAsync(CancellationToken cancellationToken)
    {
        _activationToken = cancellationToken;
        IsLoading = Metrics is null;
        await StartSubscriptionAsync(isExplicit: false, oneShot: IsPaused);
    }

    private async Task StartSubscriptionAsync(bool isExplicit, bool oneShot)
    {
        StopSubscription();
        int generation = _subscriptionGeneration;
        IsLoading = isExplicit || Metrics is null;
        if (isExplicit)
            IsRefreshing = true;

        TaskCompletionSource? firstSnapshot = oneShot
            ? new(TaskCreationOptions.RunContinuationsAsynchronously)
            : null;
        CancellationTokenSource? oneShotCancellation = null;
        if (oneShot)
        {
            oneShotCancellation = CancellationTokenSource.CreateLinkedTokenSource(_activationToken);
            _oneShotCancellation = oneShotCancellation;
        }

        int reportedError = 0;
        IDisposable? subscription = null;
        try
        {
            subscription = await Api.Client.Realtime.MetricSystem.SubscribeAsync(
                update =>
                {
                    firstSnapshot?.TrySetResult();
                    _ui.Post(() => ApplyUpdate(generation, update, isExplicit));
                },
                MetricsInterval,
                onError: exception =>
                {
                    if (Interlocked.Exchange(ref reportedError, 1) != 0)
                        return;

                    firstSnapshot?.TrySetResult();
                    _ui.Post(() => HandleSubscriptionError(generation, exception, isExplicit));
                });

            if (!IsGenerationActive(generation) || (!oneShot && IsPaused))
            {
                subscription.Dispose();
                return;
            }

            _subscription = subscription;
            if (oneShot)
                await firstSnapshot!.Task.WaitAsync(oneShotCancellation!.Token);
        }
        catch (OperationCanceledException) when (oneShotCancellation?.IsCancellationRequested == true)
        {
        }
        catch (Exception exception)
        {
            HandleSubscriptionError(generation, exception, isExplicit);
        }
        finally
        {
            if (oneShot)
            {
                if (ReferenceEquals(_subscription, subscription))
                    _subscription = null;
                subscription?.Dispose();
                if (ReferenceEquals(_oneShotCancellation, oneShotCancellation))
                    _oneShotCancellation = null;
                oneShotCancellation?.Dispose();
            }
        }
    }

    private void ApplyUpdate(
        int generation,
        MetricsUpdate<SystemMetricsResponse> update,
        bool isExplicit)
    {
        if (!IsGenerationActive(generation))
            return;

        Metrics = update.Data;
        History.Append(update.Data, update.CapturedAtUtc);
        UpdateSeries(update.Data);
        IsLoading = false;
        if (isExplicit)
            IsRefreshing = false;
    }

    private void HandleSubscriptionError(int generation, Exception exception, bool isExplicit)
    {
        if (!IsGenerationActive(generation))
            return;

        if (Metrics is null)
            IsLoading = false;
        if (!isExplicit)
            return;

        IsRefreshing = false;
        Notifications.Error("Не удалось обновить метрики", exception.Message);
    }

    private bool IsGenerationActive(int generation) => IsActive && generation == _subscriptionGeneration;

    private void StopSubscription()
    {
        _subscriptionGeneration++;

        _oneShotCancellation?.Cancel();
        _oneShotCancellation = null;

        _subscription?.Dispose();
        _subscription = null;
    }

    protected override void OnDeactivated()
    {
        StopSubscription();
        IsLoading = false;
        IsRefreshing = false;
        History.Clear();
        Metrics = null;
        MachineCpuPoints = [];
        MachineMemoryPoints = [];
        ProcessCpuPoints = [];
        ProcessMemoryPoints = [];
        NetworkPoints = [];
        GpuRows.Clear();
        _gpuSignature = "";
    }

    private void UpdateSeries(SystemMetricsResponse metrics)
    {
        MachineCpuPoints = History.MachineCpu();
        MachineMemoryPoints = History.MachineMemory();
        ProcessCpuPoints = History.ProcessCpu();
        ProcessMemoryPoints = History.ProcessMemory();
        NetworkPoints = History.Network();

        var gpus = metrics.Gpu ?? [];
        var signature = string.Join("|", gpus.Select(gpu => gpu.Id));
        if (signature != _gpuSignature)
        {
            _gpuSignature = signature;
            GpuRows.Clear();
            foreach (GpuMetricsResponse gpu in gpus)
                GpuRows.Add(new GpuRow(gpu.Id));
        }

        foreach (GpuMetricsResponse gpu in gpus)
        {
            GpuRow? row = GpuRows.FirstOrDefault(candidate => candidate.Id == gpu.Id);
            if (row is null)
                continue;

            row.Update(gpu);
            row.Points = History.GpuUtilization(gpu.Id);
        }
    }
}
