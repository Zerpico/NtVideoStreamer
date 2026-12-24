using CommunityToolkit.Mvvm.ComponentModel;
using NtStreamer.Client.Shared.Formatting;
using NtStreamer.Client.Shared.Servers;
using NtStreamer.SDK.Models.Responses;
using NtStreamer.SDK.Realtime;

namespace NtStreamer.Client.Shared.ViewModels;

/// <summary>
/// Главная страница сервера: сервер и версия, состояние каналов, исходящий поток и нагрузка на сервер
/// с историей за 30 с. Подписки живут, только пока страница открыта.
/// </summary>
public sealed partial class OverviewViewModel(ServerCatalog catalog) : ServerViewModelBase(catalog)
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(3);

    /// <summary>Точек в истории: окно 30 с при интервале 3 с.</summary>
    public const int HistoryLength = 10;

    private const double OverloadPercent = 90;

    private readonly Dictionary<string, MetricHistory> _reconnects = [];
    private RealtimeConnectionState? _channelMetricsState;
    private RealtimeConnectionState? _systemMetricsState;

    [ObservableProperty]
    public partial ServerInfoResponse? Info { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<ChannelInfoResponse>? Channels { get; private set; }

    [ObservableProperty]
    public partial ChannelsSummaryResponse? Summary { get; private set; }

    [ObservableProperty]
    public partial SystemMetricsResponse? SystemMetrics { get; private set; }

    /// <summary>Связь с хабами метрик потеряна, SDK переподключается.</summary>
    [ObservableProperty]
    public partial bool ConnectionLost { get; private set; }

    public MetricHistory Bitrate { get; } = new(HistoryLength);

    public MetricHistory Cpu { get; } = new(HistoryLength);

    public MetricHistory Memory { get; } = new(HistoryLength);

    // Сервер

    public string? ServerValue => Info is null ? null : $"v{Info.Version}";

    public string? ServerBranch => Info?.CommitBranch;

    public string? ServerUptime => SystemMetrics is null
        ? null
        : $"Работает {Units.DurationSeconds(SystemMetrics.Process.UptimeSeconds)}";

    public string? ServerProcess => SystemMetrics is null
        ? null
        : $"Процесс {Units.Bytes(SystemMetrics.Process.WorkingSetBytes)} · CPU {Units.Percent(SystemMetrics.Process.CpuUsagePercent)}";

    // Каналы

    public string? ChannelsValue => Channels is null
        ? null
        : $"{Channels.Count(c => c.Status.Phase == ChannelPhase.Live)} из {Channels.Count}";

    public string? ChannelsDetail
    {
        get
        {
            if (Channels is null)
                return null;

            if (Channels.Count == 0)
                return "Каналов нет";

            var notStarted = Channels.Count(c => c.Status.Phase is not (ChannelPhase.Disabled or ChannelPhase.Live));
            var disabled = Channels.Count(c => !c.Enabled);
            var parts = new List<string>(2);
            if (notStarted > 0)
                parts.Add($"{notStarted} {Units.Plural(notStarted, "не запущен", "не запущены", "не запущены")}");
            if (disabled > 0)
                parts.Add($"{disabled} {Units.Plural(disabled, "отключён", "отключены", "отключены")}");

            return parts.Count == 0 ? "Все в эфире" : string.Join(" · ", parts);
        }
    }

    // Общий битрейт: сколько обрабатывают все каналы вместе, есть у них зрители или нет

    public string? BitrateValue => Summary is null ? null : Units.Bitrate(Summary.TotalBitrate);

    public string? BitrateDetail
    {
        get
        {
            if (Summary is null)
                return null;

            var streaming = Summary.Channels.Count(c => c.TotalBitrate > 0);
            return streaming == 0
                ? "Потока нет ни в одном канале"
                : $"Поток в {streaming} {Units.Plural(streaming, "канале", "каналах", "каналах")}";
        }
    }

    // Нагрузка

    public string? CpuValue => SystemMetrics is null ? null : Units.Percent(SystemMetrics.Cpu.UsagePercent);

    public string? CpuDetail => SystemMetrics?.Cpu is not { } cpu
        ? null
        : string.Join(" · ", new[]
        {
            CleanCpuName(cpu.Name),
            cpu.PhysicalCores > 0 ? $"{cpu.PhysicalCores}/{cpu.LogicalThreads} потоков" : $"{cpu.LogicalThreads} потоков",
        }.Where(s => !string.IsNullOrEmpty(s)));

    public string? MemoryValue => SystemMetrics is null ? null : Units.Percent(SystemMetrics.Memory.UsagePercent);

    public string? MemoryDetail => SystemMetrics?.Memory is not { } memory
        ? null
        : $"{Units.Bytes(memory.UsedBytes)} из {Units.Bytes(memory.TotalBytes)}";

    // Требуют внимания

    public IReadOnlyList<AttentionItem> Attention
    {
        get
        {
            if (Server is not { } server)
                return [];

            var items = new List<AttentionItem>();
            foreach (var channel in Channels ?? [])
            {
                if (channel.Status.Phase is not (ChannelPhase.Disabled or ChannelPhase.Live))
                    items.Add(new(channel.Path, ChannelText.State(channel), server.ChannelHref(channel.Path)));
            }

            foreach (var (path, history) in _reconnects)
            {
                var growth = history.Count < 2 ? 0 : history[history.Count - 1] - history[0];
                if (growth > 0)
                    items.Add(new(path, $"переподключения источника +{growth:0}", server.ChannelHref(path)));
            }

            if (SystemMetrics is { } system)
            {
                var systemHref = SystemStatisticsHref(server);
                if (system.Cpu.UsagePercent > OverloadPercent)
                    items.Add(new("CPU", $"загружен на {Units.Percent(system.Cpu.UsagePercent)}", systemHref));
                if (system.Memory.UsagePercent > OverloadPercent)
                    items.Add(new("Память", $"занята на {Units.Percent(system.Memory.UsagePercent)}", systemHref));
            }

            return items;
        }
    }

    // Ссылки карточек

    public string? SettingsHref => Server?.Href(ServerRoutes.Settings);

    public string? ChannelsHref => Server?.Href(ServerRoutes.Channels);

    public string? ChannelStatisticsHref => Server?.Href(ServerRoutes.Statistics);

    public string? SystemStatisticsLink => Server is { } server ? SystemStatisticsHref(server) : null;

    protected override async Task OnActivatedAsync(ServerSession server, CancellationToken ct)
    {
        var client = server.Client;

        Load(client.Server.GetServerInfoAsync, info => Info = info);

        // Сначала подписка, потом список: изменения, случившиеся во время запроса, не потеряются.
        Track(await client.Realtime.Channel.SubscribeAsync(
            change => OnUi(() => ApplyChannelChange(change)),
            onReconnected: () => OnUi(LoadChannels),
            ct));
        LoadChannels();

        var summaryStep = BeginLoad();
        Track(await client.Realtime.MetricChannel.SubscribeSummaryAsync(
            update => OnUi(() =>
            {
                ApplySummary(update.Data);
                summaryStep.Complete();
            }),
            Interval,
            state => OnUi(() =>
            {
                _channelMetricsState = NextState(_channelMetricsState, state);
                UpdateConnectionLost();
            }),
            _ => OnUi(summaryStep.Complete)));

        var systemStep = BeginLoad();
        Track(await client.Realtime.MetricSystem.SubscribeAsync(
            update => OnUi(() =>
            {
                ApplySystem(update.Data);
                systemStep.Complete();
            }),
            Interval,
            state => OnUi(() =>
            {
                _systemMetricsState = NextState(_systemMetricsState, state);
                UpdateConnectionLost();
            }),
            _ => OnUi(systemStep.Complete)));
    }

    protected override ValueTask OnDeactivatedAsync()
    {
        Info = null;
        Channels = null;
        Summary = null;
        SystemMetrics = null;
        ConnectionLost = false;
        _channelMetricsState = null;
        _systemMetricsState = null;
        _reconnects.Clear();
        Bitrate.Clear();
        Cpu.Clear();
        Memory.Clear();
        return default;
    }

    private void LoadChannels() =>
        Load(Server!.Client.Channels.GetChannelsAsync, channels => Channels = channels);

    private void ApplyChannelChange(ChannelChangedEvent change)
    {
        // До ответа REST события не применяем: список придёт уже с ними.
        if (Channels is null)
            return;

        var list = Channels.Where(c => c.Path != change.Path && c.Path != change.PreviousPath).ToList();
        if (change.Kind != ChannelChangeKind.Removed && change.Channel is { } channel)
        {
            var index = IndexOf(Channels, change.PreviousPath ?? change.Path);
            list.Insert(index < 0 ? list.Count : Math.Min(index, list.Count), channel);
        }

        Channels = list;
    }

    private void ApplySummary(ChannelsSummaryResponse summary)
    {
        Bitrate.Add(summary.TotalBitrate);

        var seen = new HashSet<string>();
        foreach (var channel in summary.Channels)
        {
            seen.Add(channel.ChannelPath);
            if (!_reconnects.TryGetValue(channel.ChannelPath, out var history))
                _reconnects[channel.ChannelPath] = history = new MetricHistory(HistoryLength);
            history.Add(channel.SourceReconnects);
        }

        foreach (var path in _reconnects.Keys.Where(p => !seen.Contains(p)).ToList())
            _reconnects.Remove(path);

        Summary = summary;
    }

    private void ApplySystem(SystemMetricsResponse system)
    {
        Cpu.Add(system.Cpu.UsagePercent);
        Memory.Add(system.Memory.UsagePercent);
        SystemMetrics = system;
    }

    private void UpdateConnectionLost() =>
        ConnectionLost = IsLost(_channelMetricsState) || IsLost(_systemMetricsState);

    // Первое состояние подписки - Disconnected (соединение ещё не открывали): это не потеря связи.
    private static RealtimeConnectionState NextState(RealtimeConnectionState? previous, RealtimeConnectionState state) =>
        previous is null && state == RealtimeConnectionState.Disconnected ? RealtimeConnectionState.Connecting : state;

    private static bool IsLost(RealtimeConnectionState? state) =>
        state is RealtimeConnectionState.Disconnected or RealtimeConnectionState.Reconnecting;

    private static string SystemStatisticsHref(ServerSession server) =>
        $"{server.Href(ServerRoutes.Statistics)}?tab=system";

    private static int IndexOf(IReadOnlyList<ChannelInfoResponse> channels, string path)
    {
        for (var i = 0; i < channels.Count; i++)
        {
            if (channels[i].Path == path)
                return i;
        }

        return -1;
    }

    private static string? CleanCpuName(string? name) =>
        name?.Replace("(R)", "").Replace("(TM)", "").Replace(" CPU", "").Split('@')[0].Trim();
}

/// <summary>Проблема в блоке «Требуют внимания»: что, в чём дело и где разбираться.</summary>
public sealed record AttentionItem(string Subject, string Problem, string Href);
