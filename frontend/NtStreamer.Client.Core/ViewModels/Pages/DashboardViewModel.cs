using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NtStreamer.Client.Core.Helpers;
using NtStreamer.Client.Core.Models;
using NtStreamer.SDK.Models;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Client.Core.ViewModels.Pages;

/// <summary>
/// Обзор сервера: версия/сборка, общие метрики (каналы, подписчики, битрейт) и таблица каналов
/// с текущими метриками. Снимок поднимается при активации и по кнопке "Обновить".
/// </summary>
public sealed partial class DashboardViewModel : ServerPageViewModel
{
    /// <summary>Page key: registration, menu icon (MainView.axaml), links.</summary>
    public const string PageKey = "dashboard";

    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<DashboardChannelRow> Channels { get; private set; } = [];

    [ObservableProperty]
    public partial string Version { get; private set; } = "-";

    /// <summary>Время сборки · хэш коммита.</summary>
    [ObservableProperty]
    public partial string Build { get; private set; } = "-";

    [ObservableProperty]
    public partial int TotalChannels { get; private set; }

    [ObservableProperty]
    public partial int ActiveChannels { get; private set; }

    [ObservableProperty]
    public partial int TotalSubscribers { get; private set; }

    [ObservableProperty]
    public partial string TotalBitrate { get; private set; } = "-";

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync(CancellationToken.None);

    protected override async Task OnActivatedAsync(CancellationToken cancellationToken) => await LoadAsync(cancellationToken);

    private async Task LoadAsync(CancellationToken ct)
    {
        IsLoading = true;
        try
        {
            var infoTask = Api.Client.GetServerInfoAsync(ct);
            var channelsTask = Api.Client.GetChannelsAsync(ct);
            var metricsTask = Api.Client.GetServerMetricsAsync(ct);
            await Task.WhenAll(infoTask, channelsTask, metricsTask);

            var info = infoTask.Result;
            var channels = channelsTask.Result;
            var metrics = metricsTask.Result;
            if (ct.IsCancellationRequested)
                return;
            var metricsByPath = metrics.Channels.ToDictionary(c => c.ChannelPath);

            Version = info.Version;

            var parts = new List<string>();
            if (DateTime.TryParse(info.BuildTime, out var buildTime))
                parts.Add(buildTime.ToLocalTime().ToString("dd.MM.yyyy HH:mm"));
            if (!string.IsNullOrEmpty(info.CommitHash))
                parts.Add(info.CommitHash[..Math.Min(12, info.CommitHash.Length)]);
            Build = parts.Count > 0 ? string.Join(" · ", parts) : "-";

            TotalChannels = channels.Count;
            ActiveChannels = channels.Count(c => c.Enabled && c.IsActive);
            TotalSubscribers = metrics.TotalSubscribers;
            TotalBitrate = FormatHelpers.FormatBitrate(metrics.TotalBitrate);

            Channels = channels
                .Select(c => new DashboardChannelRow(c, metricsByPath.GetValueOrDefault(c.Path)))
                .ToArray();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception e)
        {
            Notifications.Error("Не удалось загрузить данные сервера", e.Message);
        }
        finally
        {
            IsLoading = false;
        }
    }

    protected override void OnDeactivated() => Channels = [];
}