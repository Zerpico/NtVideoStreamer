using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NtStreamer.Client.Ui.Models;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Client.Ui.ViewModels.Pages;

/// <summary>
/// Диагностика: метрики сервера (битрейт, подписчики) с поллингом раз в секунду и история для
/// графиков, плюс разворачиваемые карточки каналов с пайплайном (битрейт/латентность по стадиям)
/// и таблицей подписчиков. Пауза останавливает поллинг, история не растёт.
/// </summary>
public sealed partial class DiagnosticsViewModel : ServerPageViewModel
{
    /// <summary>Page key: registration, menu icon (MainView.axaml), links.</summary>
    public const string PageKey = "diagnostics";

    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(1);

    /// <summary>Режим графиков пайплайна развёрнутых каналов.</summary>
    [ObservableProperty]
    public partial ChartMode Mode { get; private set; } = ChartMode.Latency;

    public bool IsLatencyMode => Mode == ChartMode.Latency;

    public bool IsBitrateMode => Mode == ChartMode.Bitrate;

    partial void OnModeChanged(ChartMode value)
    {
        OnPropertyChanged(nameof(IsLatencyMode));
        OnPropertyChanged(nameof(IsBitrateMode));
    }

    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    [ObservableProperty]
    public partial bool IsRefreshing { get; private set; }

    /// <summary>Пауза поллинга.</summary>
    [ObservableProperty]
    public partial bool IsPaused { get; private set; }

    [ObservableProperty]
    public partial ServerMetricsResponse? Metrics { get; private set; }

    /// <summary>История серверных метрик: битрейт/подписчики и стадии пайплайна каналов.</summary>
    public MetricsHistory History { get; } = new(30);

    [ObservableProperty]
    public partial IReadOnlyList<ChartPoint> ServerBitratePoints { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<ChartPoint> ServerSubscribersPoints { get; private set; } = [];

    public ObservableCollection<DiagnosticsChannelRow> Rows { get; } = new();

    [RelayCommand]
    private void TogglePause() => IsPaused = !IsPaused;

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync(CancellationToken.None, isExplicit: true);

    [RelayCommand]
    private void LatencyMode() => SetMode(ChartMode.Latency);

    [RelayCommand]
    private void BitrateMode() => SetMode(ChartMode.Bitrate);

    [RelayCommand]
    private void ToggleExpand(DiagnosticsChannelRow row) => row.IsExpanded = !row.IsExpanded;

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
        // Do not flash the loading bar on background polls; it shifts the whole page.
        IsLoading = isExplicit || Metrics is null;
        if (isExplicit)
            IsRefreshing = true;
        try
        {
            var metrics = await Api.Client.GetServerMetricsAsync(ct);
            if (ct.IsCancellationRequested)
                return;
            Metrics = metrics;
            History.Append(metrics);
            ServerBitratePoints = History.ServerBitrate();
            ServerSubscribersPoints = History.ServerSubscribers();
            UpdateRows(metrics.Channels);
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
        // Drop the per-channel/track/stage history and the rows while the page is hidden.
        History.Clear();
        Metrics = null;
        ServerBitratePoints = [];
        ServerSubscribersPoints = [];
        Rows.Clear();
    }

    private void SetMode(ChartMode mode)
    {
        if (Mode == mode)
            return;
        Mode = mode;
        foreach (var row in Rows)
            row.UpdateMode(mode);
    }

    private void UpdateRows(IReadOnlyList<ChannelMetricsResponse> channels)
    {
        var alive = new HashSet<string>(StringComparer.Ordinal);
        foreach (var channel in channels)
            alive.Add(channel.ChannelPath);

        for (int i = Rows.Count - 1; i >= 0; i--)
            if (!alive.Contains(Rows[i].Path))
                Rows.RemoveAt(i);

        foreach (var channel in channels)
        {
            var row = Rows.FirstOrDefault(r => r.Path == channel.ChannelPath);
            if (row is null)
            {
                row = new DiagnosticsChannelRow
                {
                    History = History,
                    Mode = Mode,
                };
                Rows.Add(row);
            }
            row.Update(channel);
        }
    }
}