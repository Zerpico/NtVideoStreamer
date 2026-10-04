using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NtStreamer.SDK.Models;
using NtStreamer.SDK.Models.Requests;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Client.Core.ViewModels.Pages;

/// <summary>
/// Сетевые настройки сервера: порты HTTP и RTSP. Значения поднимаются при активации, сохраняются
/// одним запросом; после сохранения сервер перезапускает HTTP-слушатели ("Настройки применены").
/// </summary>
public sealed partial class ServerConfigViewModel : ServerPageViewModel
{
    /// <summary>Page key: registration, menu icon (MainView.axaml), links.</summary>
    public const string PageKey = "server-config";

    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    [ObservableProperty]
    public partial bool IsSaving { get; private set; }

    [ObservableProperty]
    public partial int HttpPort { get; set; }

    [ObservableProperty]
    public partial int RtspPort { get; set; }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (HttpPort <= 0 || HttpPort > ushort.MaxValue || RtspPort <= 0 || RtspPort > ushort.MaxValue)
        {
            Notifications.Error("Ошибка сохранения настроек", "Порты должны быть в диапазоне 1..65535.");
            return;
        }

        IsSaving = true;
        try
        {
            await Api.Client.ChangeServerEndpointsAsync(new ServerEndpointsRequest
            {
                Protocols = new[]
                {
                    new ServerProtocolRequest { Name = StreamTransport.Http, Port = (ushort)HttpPort },
                    new ServerProtocolRequest { Name = StreamTransport.Rtsp, Port = (ushort)RtspPort },
                }
            });
            Notifications.Success("Настройки применены", "Сервер будет перезапущен");
        }
        catch (Exception e)
        {
            Notifications.Error("Ошибка сохранения настроек", e.Message);
        }
        finally
        {
            IsSaving = false;
        }
    }

    [RelayCommand]
    private async Task ResetAsync()
    {
        try
        {
            await LoadEndpointsAsync(CancellationToken.None);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception e)
        {
            Notifications.Error("Не удалось загрузить настройки", e.Message);
        }
    }

    protected override async Task OnActivatedAsync(CancellationToken cancellationToken)
    {
        try
        {
            await LoadEndpointsAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception e)
        {
            Notifications.Error("Не удалось загрузить настройки", e.Message);
        }
    }

    private async Task LoadEndpointsAsync(CancellationToken ct)
    {
        IsLoading = true;
        try
        {
            var info = await Api.Client.GetServerEndpointsAsync(ct);
            HttpPort = PortOf(info, StreamTransport.Http);
            RtspPort = PortOf(info, StreamTransport.Rtsp);
        }
        finally
        {
            IsLoading = false;
        }
    }

    private static int PortOf(ServerEndpointsResponse info, StreamTransport transport)
    {
        var protocol = info.Protocols.FirstOrDefault(p => p.Name == transport);
        return protocol is null ? 0 : protocol.Port;
    }
}