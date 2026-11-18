using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NtStreamer.Client.Core.Abstractions;
using NtStreamer.Client.Core.Models.Metrics;
using NtStreamer.Client.Ui.Services;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Client.Ui.ViewModels.Pages;

/// <summary>
/// Диагностика: сводные метрики обновляются постоянно, детали канала запрашиваются только
/// пока раскрыта его карточка.
/// </summary>
public sealed partial class DiagnosticsViewModel : ServerPageViewModel
{
    public const string PageKey = "diagnostics";

    private static readonly TimeSpan MetricsInterval = TimeSpan.FromSeconds(1);

    private readonly IUiDispatcher _ui;
    private readonly Dictionary<string, IDisposable> _detailSubscriptions = new(StringComparer.OrdinalIgnoreCase);
    private IDisposable? _summarySubscription;
    private int _summaryGeneration;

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
    public partial ChannelsSummaryResponse? Metrics { get; private set; }

    /// <summary>История сводки и detail-метрик раскрытых каналов.</summary>
    public MetricsHistory History { get; } = new(30);

    [ObservableProperty]
    public partial IReadOnlyList<ChartPoint> ServerBitratePoints { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<ChartPoint> ServerSubscribersPoints { get; private set; } = [];

    public ObservableCollection<DiagnosticsChannelRow> Rows { get; } = new();

    public DiagnosticsViewModel() : this(new AvaloniaUiDispatcher())
    {
    }

    public DiagnosticsViewModel(IUiDispatcher ui) => _ui = ui;

    [RelayCommand]
    private void LatencyMode() => SetMode(ChartMode.Latency);

    [RelayCommand]
    private void BitrateMode() => SetMode(ChartMode.Bitrate);

    [RelayCommand]
    private async Task ToggleExpandAsync(DiagnosticsChannelRow row)
    {
        if (!IsActive)
            return;

        row.IsExpanded = !row.IsExpanded;
        if (row.IsExpanded)
            await SubscribeDetailAsync(row);
        else
            RemoveDetailSubscription(row, clearDetail: true);
    }

    protected override async Task OnActivatedAsync(CancellationToken cancellationToken)
    {
        IsLoading = Metrics is null;
        int generation = ++_summaryGeneration;

        IDisposable subscription = await Api.Client.Realtime.MetricChannel.SubscribeSummaryAsync(
            OnSummaryUpdated,
            MetricsInterval,
            onError: OnSummaryError);

        // SDK сейчас возвращает подписку синхронно, но контракт не гарантирует этого:
        // не оставляем живой подписку, если страницу уже закрыли.
        if (generation != _summaryGeneration || !IsActive)
        {
            subscription.Dispose();
            return;
        }

        _summarySubscription = subscription;
    }

    protected override void OnDeactivated()
    {
        _summaryGeneration++;
        _summarySubscription?.Dispose();
        _summarySubscription = null;
        foreach (IDisposable subscription in _detailSubscriptions.Values)
            subscription.Dispose();
        _detailSubscriptions.Clear();

        History.Clear();
        Metrics = null;
        IsLoading = false;
        ServerBitratePoints = [];
        ServerSubscribersPoints = [];
        Rows.Clear();
    }

    private void OnSummaryUpdated(MetricsUpdate<ChannelsSummaryResponse> update)
    {
        _ui.Post(() => ApplySummary(update));
    }

    private void ApplySummary(MetricsUpdate<ChannelsSummaryResponse> update)
    {
        if (!IsActive)
            return;

        Metrics = update.Data;
        History.AppendSummary(update.Data, update.CapturedAtUtc);
        ServerBitratePoints = History.ServerBitrate();
        ServerSubscribersPoints = History.ServerSubscribers();
        UpdateRows(update.Data.Channels);
        IsLoading = false;
    }

    private void OnSummaryError(Exception exception)
    {
        _ui.Post(() =>
        {
            if (IsActive && Metrics is null)
                IsLoading = false;
        });
    }

    private async Task SubscribeDetailAsync(DiagnosticsChannelRow row)
    {
        if (_detailSubscriptions.ContainsKey(row.Path))
            return;

        IDisposable subscription = await Api.Client.Realtime.MetricChannel.SubscribeDetailAsync(
            row.Path,
            update => OnDetailUpdated(row.Path, update),
            includeSubscribers: true,
            interval: MetricsInterval,
            onError: OnDetailError);

        if (!IsActive || !row.IsExpanded || !Rows.Contains(row))
        {
            subscription.Dispose();
            return;
        }

        if (!_detailSubscriptions.TryAdd(row.Path, subscription))
            subscription.Dispose();
    }

    private void OnDetailUpdated(string channelPath, ChannelDetailMetricsUpdate update)
    {
        _ui.Post(() =>
        {
            if (!IsActive)
                return;

            DiagnosticsChannelRow? row = FindRow(channelPath);
            if (row is null || !row.IsExpanded)
                return;

            History.AppendChannelDetail(update.Data, update.CapturedAtUtc);
            row.UpdateDetail(update.Data);
        });
    }

    private void OnDetailError(Exception exception) =>
        System.Diagnostics.Trace.TraceWarning($"Channel metrics subscription failed: {exception}");

    private void UpdateRows(IReadOnlyList<ChannelMetricsSummaryResponse> channels)
    {
        var alive = new HashSet<string>(channels.Select(channel => channel.ChannelPath), StringComparer.OrdinalIgnoreCase);
        for (int i = Rows.Count - 1; i >= 0; i--)
        {
            DiagnosticsChannelRow row = Rows[i];
            if (alive.Contains(row.Path))
                continue;

            RemoveDetailSubscription(row, clearDetail: false);
            Rows.RemoveAt(i);
        }

        foreach (ChannelMetricsSummaryResponse channel in channels)
        {
            DiagnosticsChannelRow? row = FindRow(channel.ChannelPath);
            if (row is null)
            {
                row = new DiagnosticsChannelRow { History = History };
                row.UpdateMode(Mode);
                Rows.Add(row);
            }

            row.UpdateSummary(channel);
        }
    }

    private void RemoveDetailSubscription(DiagnosticsChannelRow row, bool clearDetail)
    {
        if (_detailSubscriptions.Remove(row.Path, out IDisposable? subscription))
            subscription.Dispose();
        if (clearDetail)
            row.ClearDetail();
    }

    private DiagnosticsChannelRow? FindRow(string channelPath) =>
        Rows.FirstOrDefault(row => string.Equals(row.Path, channelPath, StringComparison.OrdinalIgnoreCase));

    private void SetMode(ChartMode mode)
    {
        if (Mode == mode)
            return;
        Mode = mode;
        foreach (DiagnosticsChannelRow row in Rows)
            row.UpdateMode(mode);
    }
}
