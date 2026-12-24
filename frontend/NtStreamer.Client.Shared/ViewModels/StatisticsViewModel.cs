using CommunityToolkit.Mvvm.ComponentModel;
using NtStreamer.Client.Shared.Errors;
using NtStreamer.Client.Shared.Formatting;
using NtStreamer.Client.Shared.Servers;
using NtStreamer.SDK.Models;
using NtStreamer.SDK.Models.Responses;
using NtStreamer.SDK.Realtime;

namespace NtStreamer.Client.Shared.ViewModels;

public enum StatisticsChartMode
{
    Latency,
    Bitrate
}

/// <summary>Подписки и live-состояние вкладки «Статистика».</summary>
public sealed partial class StatisticsViewModel(ServerCatalog catalog) : ServerViewModelBase(catalog)
{
    public static readonly TimeSpan ChannelInterval = TimeSpan.FromSeconds(1);
    public static readonly TimeSpan SystemInterval = TimeSpan.FromSeconds(2);
    public const int HistoryLength = 30;

    private readonly Dictionary<(int Track, MetricsStage Stage), StatisticsStageViewModel> _stageHistory = [];
    private readonly Dictionary<string, MetricHistory> _gpuHistory = new(StringComparer.Ordinal);
    private SubscriptionSlot? _detailSlot;
    private RealtimeConnectionState? _summaryState;
    private RealtimeConnectionState? _systemState;
    private RealtimeConnectionState? _detailState;
    private int _detailGeneration;

    [ObservableProperty] public partial ChannelsSummaryResponse? Summary { get; private set; }
    [ObservableProperty] public partial SystemMetricsResponse? SystemMetrics { get; private set; }
    [ObservableProperty] public partial ChannelMetricsResponse? SelectedDetail { get; private set; }
    [ObservableProperty] public partial IReadOnlyList<StatisticsTrackViewModel> SelectedTracks { get; private set; } = [];
    [ObservableProperty] public partial string? SelectedChannelPath { get; private set; }
    [ObservableProperty] public partial UiError? DetailError { get; private set; }
    [ObservableProperty] public partial bool IsDetailLoading { get; private set; }
    [ObservableProperty] public partial bool ConnectionLost { get; private set; }
    [ObservableProperty] public partial StatisticsChartMode ChartMode { get; set; } = StatisticsChartMode.Latency;

    public MetricHistory TotalBitrate { get; } = new(HistoryLength);
    public MetricHistory TotalSubscribers { get; } = new(HistoryLength);
    public MetricHistory MachineCpu { get; } = new(HistoryLength);
    public MetricHistory MachineMemory { get; } = new(HistoryLength);
    public MetricHistory ProcessCpu { get; } = new(HistoryLength);
    public MetricHistory ProcessMemory { get; } = new(HistoryLength);
    public MetricHistory NetworkReceived { get; } = new(HistoryLength);
    public MetricHistory NetworkSent { get; } = new(HistoryLength);

    public int ActiveChannels => Summary?.Channels.Count(channel => channel.TotalBitrate > 0) ?? 0;

    public MetricHistory GpuHistory(string gpuId, GpuEngine engine)
    {
        var key = $"{gpuId}::{engine}";
        if (!_gpuHistory.TryGetValue(key, out var history))
            _gpuHistory[key] = history = new MetricHistory(HistoryLength);
        return history;
    }

    protected override async Task OnActivatedAsync(ServerSession server, CancellationToken ct)
    {
        _summaryState = _systemState = _detailState = null;
        _detailSlot = new SubscriptionSlot();
        Track(_detailSlot);

        var summaryStep = BeginLoad();
        Track(await server.Client.Realtime.MetricChannel.SubscribeSummaryAsync(
            update => OnUi(() =>
            {
                ApplySummary(update.Data);
                summaryStep.Complete();
            }),
            ChannelInterval,
            onConnectionStateChanged: state => OnUi(() =>
            {
                _summaryState = NextState(_summaryState, state);
                UpdateConnectionState();
            }),
            onError: error => OnUi(() =>
            {
                summaryStep.Complete();
                if (Summary is null)
                    ReportError(error);
            })));

        var systemStep = BeginLoad();
        Track(await server.Client.Realtime.MetricSystem.SubscribeAsync(
            update => OnUi(() =>
            {
                ApplySystem(update.Data);
                systemStep.Complete();
            }),
            SystemInterval,
            onConnectionStateChanged: state => OnUi(() =>
            {
                _systemState = NextState(_systemState, state);
                UpdateConnectionState();
            }),
            onError: error => OnUi(() =>
            {
                systemStep.Complete();
                if (SystemMetrics is null)
                    ReportError(error);
            })));
    }

    protected override ValueTask OnDeactivatedAsync()
    {
        _detailGeneration++;
        _detailSlot = null;
        _summaryState = _systemState = _detailState = null;
        Summary = null;
        SystemMetrics = null;
        SelectedDetail = null;
        SelectedTracks = [];
        SelectedChannelPath = null;
        DetailError = null;
        IsDetailLoading = false;
        ConnectionLost = false;
        TotalBitrate.Clear();
        TotalSubscribers.Clear();
        MachineCpu.Clear();
        MachineMemory.Clear();
        ProcessCpu.Clear();
        ProcessMemory.Clear();
        NetworkReceived.Clear();
        NetworkSent.Clear();
        _gpuHistory.Clear();
        _stageHistory.Clear();
        return default;
    }

    public async Task ToggleChannelAsync(string path)
    {
        if (Server is not { } server || !IsActive)
            return;

        if (string.Equals(SelectedChannelPath, path, StringComparison.Ordinal))
        {
            CollapseChannel();
            return;
        }

        CollapseChannel();
        var generation = ++_detailGeneration;
        SelectedChannelPath = path;
        DetailError = null;
        IsDetailLoading = true;
        var onUi = CaptureUi();

        try
        {
            var subscription = await server.Client.Realtime.MetricChannel.SubscribeDetailAsync(
                path,
                update => onUi(() =>
                {
                    if (generation != _detailGeneration || !string.Equals(SelectedChannelPath, path, StringComparison.Ordinal))
                        return;
                    ApplyDetail(update.Data, update.CapturedAtUtc);
                }),
                includeSubscribers: true,
                interval: ChannelInterval,
                onConnectionStateChanged: state => onUi(() =>
                {
                    if (generation != _detailGeneration)
                        return;
                    _detailState = NextState(_detailState, state);
                    UpdateConnectionState();
                }),
                onError: error => onUi(() =>
                {
                    if (generation != _detailGeneration)
                        return;
                    IsDetailLoading = false;
                    DetailError = UiError.FromException(error);
                    _detailState = RealtimeConnectionState.Disconnected;
                    UpdateConnectionState();
                }));

            if (!IsActive || generation != _detailGeneration || !string.Equals(SelectedChannelPath, path, StringComparison.Ordinal))
                subscription.Dispose();
            else
                _detailSlot?.Replace(subscription);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            if (generation == _detailGeneration)
            {
                IsDetailLoading = false;
                DetailError = UiError.FromException(exception);
            }
        }
    }

    private void CollapseChannel()
    {
        _detailGeneration++;
        _detailSlot?.Clear();
        _detailState = null;
        SelectedChannelPath = null;
        SelectedDetail = null;
        SelectedTracks = [];
        DetailError = null;
        IsDetailLoading = false;
        _stageHistory.Clear();
        UpdateConnectionState();
    }

    private void ApplySummary(ChannelsSummaryResponse summary)
    {
        Summary = summary;
        TotalBitrate.Add(summary.TotalBitrate);
        TotalSubscribers.Add(summary.TotalSubscribers);

        if (SelectedChannelPath is { } selected && !summary.Channels.Any(channel => channel.ChannelPath == selected))
            CollapseChannel();
    }

    private void ApplySystem(SystemMetricsResponse metrics)
    {
        SystemMetrics = metrics;
        MachineCpu.Add(metrics.Cpu.UsagePercent);
        MachineMemory.Add(UnitConversions.BytesToMegabytes(metrics.Memory.UsedBytes));
        ProcessCpu.Add(metrics.Process.CpuUsagePercent);
        ProcessMemory.Add(UnitConversions.BytesToMegabytes(metrics.Process.WorkingSetBytes));

        var received = UnitConversions.BytesPerSecondToMegabitsPerSecond(metrics.Network.Sum(network => network.ReceivedBytesPerSec));
        var sent = UnitConversions.BytesPerSecondToMegabitsPerSecond(metrics.Network.Sum(network => network.SentBytesPerSec));
        NetworkReceived.Add(received);
        NetworkSent.Add(sent);

        var alive = new HashSet<string>(StringComparer.Ordinal);
        foreach (var gpu in metrics.Gpu)
        foreach (var engine in gpu.Utilization)
        {
            var key = $"{gpu.Id}::{engine.Engine}";
            alive.Add(key);
            if (!_gpuHistory.TryGetValue(key, out var history))
                _gpuHistory[key] = history = new MetricHistory(HistoryLength);
            history.Add(UnitConversions.FractionToPercent(engine.Utilization));
        }
        foreach (var key in _gpuHistory.Keys.Where(key => !alive.Contains(key)).ToArray())
            _gpuHistory.Remove(key);
    }

    private void ApplyDetail(ChannelMetricsResponse detail, DateTimeOffset capturedAtUtc)
    {
        SelectedDetail = detail;
        var alive = new HashSet<(int Track, MetricsStage Stage)>();
        var tracks = new List<StatisticsTrackViewModel>(detail.Tracks.Count);
        foreach (var track in detail.Tracks)
        {
            var stages = new List<StatisticsStageViewModel>(track.Stages.Count);
            foreach (var stage in track.Stages)
            {
                var key = (track.TrackIndex, stage.Stage);
                alive.Add(key);
                if (!_stageHistory.TryGetValue(key, out var history))
                    _stageHistory[key] = history = new StatisticsStageViewModel(stage.Stage);
                history.Update(stage, capturedAtUtc);
                stages.Add(history);
            }
            tracks.Add(StatisticsTrackViewModel.From(track, stages));
        }
        foreach (var key in _stageHistory.Keys.Where(key => !alive.Contains(key)).ToArray())
            _stageHistory.Remove(key);

        SelectedTracks = tracks;
        IsDetailLoading = false;
        DetailError = null;
        _detailState = RealtimeConnectionState.Connected;
        UpdateConnectionState();
    }

    private void UpdateConnectionState() =>
        ConnectionLost = IsLost(_summaryState) || IsLost(_systemState) || IsLost(_detailState);

    private static RealtimeConnectionState NextState(RealtimeConnectionState? previous, RealtimeConnectionState current) =>
        previous is null && current == RealtimeConnectionState.Disconnected ? RealtimeConnectionState.Connecting : current;

    private static bool IsLost(RealtimeConnectionState? state) =>
        state is RealtimeConnectionState.Disconnected or RealtimeConnectionState.Reconnecting;

    private sealed class SubscriptionSlot : IDisposable
    {
        private IDisposable? _current;
        private bool _disposed;

        public void Replace(IDisposable subscription)
        {
            if (_disposed)
            {
                subscription.Dispose();
                return;
            }
            Interlocked.Exchange(ref _current, subscription)?.Dispose();
        }

        public void Clear() => Interlocked.Exchange(ref _current, null)?.Dispose();

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Clear();
        }
    }
}

public sealed class StatisticsStageViewModel(MetricsStage stage)
{
    public MetricsStage Stage { get; } = stage;
    public StageMetricsResponse Current { get; private set; } = new() { Stage = stage };
    public MetricHistory Bitrate { get; } = new(StatisticsViewModel.HistoryLength);
    public MetricHistory Latency { get; } = new(StatisticsViewModel.HistoryLength);

    public void Update(StageMetricsResponse stageMetrics, DateTimeOffset sampledAt)
    {
        Current = stageMetrics;
        Bitrate.Add(stageMetrics.Bitrate, sampledAt);
        Latency.Add(stageMetrics.AvgDuration.TotalMilliseconds, sampledAt);
    }
}

public sealed record StatisticsTrackViewModel(
    int TrackIndex,
    string Type,
    CodecType Codec,
    string Details,
    long Errors,
    IReadOnlyList<StatisticsStageViewModel> Stages)
{
    public static StatisticsTrackViewModel From(TrackMetricsResponse track, IReadOnlyList<StatisticsStageViewModel> stages)
    {
        var details = track switch
        {
            VideoTrackMetricsResponse video => $"{video.Width} × {video.Height} · {video.FrameRate:0.##} fps",
            AudioTrackMetricsResponse audio => $"{Units.SampleRate(audio.SampleRate)} · {audio.Channels} кан.",
            _ => ""
        };
        var type = ChannelText.TrackTypeLabel(track);
        return new StatisticsTrackViewModel(track.TrackIndex, type, track.Codec, details,
            track.Stages.Sum(stage => stage.Errors), stages);
    }
}
