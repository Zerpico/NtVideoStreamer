using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NtStreamer.Client.Core.Helpers;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Client.Ui.ViewModels.Pages;

/// <summary>Краткая статическая сводка приложения, каналов и машины-сервера.</summary>
public sealed partial class DashboardViewModel : ServerPageViewModel
{
    public const string PageKey = "dashboard";

    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    [ObservableProperty]
    public partial string Version { get; private set; } = "-";

    [ObservableProperty]
    public partial string ChannelSummary { get; private set; } = "0 / 0";

    [ObservableProperty]
    public partial string OperatingSystem { get; private set; } = "-";

    [ObservableProperty]
    public partial string CpuName { get; private set; } = "-";

    [ObservableProperty]
    public partial string TotalMemory { get; private set; } = "-";

    [ObservableProperty]
    public partial string GpuSummary { get; private set; } = "-";

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync(CancellationToken.None);

    protected override async Task OnActivatedAsync(CancellationToken cancellationToken) =>
        await LoadAsync(cancellationToken);

    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        IsLoading = true;
        try
        {
            Task<ServerInfoResponse> infoTask = Api.Client.GetServerInfoAsync(cancellationToken);
            Task<IReadOnlyList<ChannelInfoResponse>> channelsTask = Api.Client.GetChannelsAsync(cancellationToken);
            Task<SystemMetricsResponse> machineTask = Api.Client.GetSystemMetricsAsync(cancellationToken);
            await Task.WhenAll(infoTask, channelsTask, machineTask);

            if (cancellationToken.IsCancellationRequested)
                return;

            ApplyServerInfo(infoTask.Result);
            ApplyChannels(channelsTask.Result);
            ApplyMachineInfo(machineTask.Result);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            Notifications.Error("Не удалось загрузить сводку сервера", exception.Message);
        }
        finally
        {
            IsLoading = false;
        }
    }

    private void ApplyServerInfo(ServerInfoResponse info)
    {
        Version = info.Version;
    }

    private void ApplyChannels(IReadOnlyList<ChannelInfoResponse> channels)
    {
        int activeChannels = channels.Count(channel => channel.Enabled && channel.IsActive);
        ChannelSummary = $"{channels.Count} / {activeChannels}";
    }

    private void ApplyMachineInfo(SystemMetricsResponse system)
    {
        OperatingSystem = system.Os.Type switch
        {
            OsType.windows => "Windows",
            OsType.linux => "Linux",
            OsType.macos => "macOS",
            OsType.freebsd => "FreeBSD",
            _ => "-"
        };

        CpuName = string.IsNullOrWhiteSpace(system.Cpu.Name)
            ? "-"
            : system.Cpu.Name.Replace(" Processor", string.Empty, StringComparison.OrdinalIgnoreCase).Trim();

        TotalMemory = system.Memory.TotalBytes > 0 ? FormatHelpers.FormatBytes(system.Memory.TotalBytes) : "-";

        var gpus = system.Gpu ?? [];
        GpuSummary = gpus.Count == 0
            ? "Не обнаружена"
            : gpus.Count == 1
                ? gpus[0].Name
                : $"{gpus[0].Name} и ещё {gpus.Count - 1}";
    }
}
