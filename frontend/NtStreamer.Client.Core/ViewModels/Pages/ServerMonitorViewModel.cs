using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NtStreamer.Client.Core.Models;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Client.Core.ViewModels.Pages;

/// <summary>
/// Монитор сервера: системные метрики машины/процесса/сети/GPU с поллингом раз в 2 с и историей
/// за скользящее окно для графиков. Пауза приостанавливает получение снимков, история не растёт.
/// </summary>
public sealed partial class ServerMonitorViewModel : ServerPageViewModel
{
    /// <summary>Page key: registration, menu icon (MainView.axaml), links.</summary>
    public const string PageKey = "server-monitor";

    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);

    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    [ObservableProperty]
    public partial bool IsRefreshing { get; private set; }

    /// <summary>Пауза поллинга: снимки не запрашиваются и история не растёт.</summary>
    [ObservableProperty]
    public partial bool IsPaused { get; private set; }

    [ObservableProperty]
    public partial SystemMetricsResponse? Metrics { get; private set; }

    /// <summary>История системных метрик для графиков страницы.</summary>
    public SystemMetricsHistory History { get; } = new(30);

    [RelayCommand]
    private void TogglePause() => IsPaused = !IsPaused;

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync(CancellationToken.None, isExplicit: true);

    protected override async Task OnActivatedAsync(CancellationToken cancellationToken)
    {
        await LoadAsync(cancellationToken, isExplicit: false);

        using var timer = new PeriodicTimer(PollInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken))
            {
                if (!IsPaused)
                    await LoadAsync(cancellationToken, isExplicit: false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private async Task LoadAsync(CancellationToken ct, bool isExplicit)
    {
        // The indeterminate bar must not flash on every background poll (it would shift the whole
        // page, charts included). Show it only before the first snapshot or on an explicit refresh.
        IsLoading = isExplicit || Metrics is null;
        if (isExplicit)
            IsRefreshing = true;
        try
        {
            var metrics = await Api.Client.GetSystemMetricsAsync(ct);
            if (ct.IsCancellationRequested)
                return;
            Metrics = metrics;
            History.Append(metrics);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception e)
        {
            // Тихий сбой поллинга; громкая ошибка - только по явному действию пользователя.
            if (isExplicit)
                Notifications.Error("Не удалось обновить метрики", e.Message);
        }
        finally
        {
            IsLoading = false;
            IsRefreshing = false;
        }
    }

    protected override void OnDeactivated()
    {
        // Stop accumulating and drop the history while the page is hidden; it refills on return.
        History.Clear();
        Metrics = null;
    }
}