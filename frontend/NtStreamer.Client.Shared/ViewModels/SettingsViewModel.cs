using CommunityToolkit.Mvvm.ComponentModel;
using NtStreamer.Client.Shared.Errors;
using NtStreamer.Client.Shared.Servers;
using NtStreamer.SDK;
using NtStreamer.SDK.Models;
using NtStreamer.SDK.Models.Requests;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Client.Shared.ViewModels;

/// <summary>Loads server metadata and applies HTTP/RTSP port changes with restart monitoring.</summary>
public sealed partial class SettingsViewModel : ServerViewModelBase
{
    private readonly ServerCatalog _catalog;
    private CancellationToken _activationToken;

    public SettingsViewModel(ServerCatalog catalog) : base(catalog) => _catalog = catalog;

    [ObservableProperty]
    public partial ServerInfoResponse? Info { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUnsavedChanges), nameof(RequiresRestart), nameof(PortsValid), nameof(CanSaveSettings))]
    public partial ServerEndpointsResponse? Endpoints { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUnsavedChanges), nameof(RequiresRestart), nameof(PortsValid), nameof(CanSaveSettings), nameof(WebSocketPort))]
    public partial int HttpPort { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUnsavedChanges), nameof(RequiresRestart), nameof(PortsValid), nameof(CanSaveSettings))]
    public partial int RtspPort { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUnsavedChanges), nameof(RequiresRestart), nameof(PortsValid), nameof(CanSaveSettings))]
    public partial int RtmpPort { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSaveSettings))]
    public partial bool IsSavingSettings { get; private set; }

    [ObservableProperty] public partial bool IsRestarting { get; private set; }
    [ObservableProperty] public partial UiError? SaveError { get; private set; }
    [ObservableProperty] public partial string? SaveStatus { get; private set; }

    private bool PortsChanged => Endpoints is not null
        && (HttpPort != ProtocolPort(Endpoints, StreamTransport.Http)
            || RtspPort != ProtocolPort(Endpoints, StreamTransport.Rtsp)
            || RtmpPort != ProtocolPort(Endpoints, StreamTransport.Rtmp));

    public bool HasUnsavedChanges => PortsChanged;
    public bool RequiresRestart => PortsChanged;
    public bool PortsValid => IsValidPort(HttpPort) && IsValidPort(RtspPort) && IsValidPort(RtmpPort);
    public bool CanSaveSettings => Endpoints is not null && HasUnsavedChanges && !IsSavingSettings && PortsValid;

    /// <summary>WebSocket is served by the HTTP listener and has no independent port.</summary>
    public int WebSocketPort => HttpPort;

    protected override Task OnActivatedAsync(ServerSession server, CancellationToken ct)
    {
        _activationToken = ct;
        Load(server.Client.Server.GetServerInfoAsync, info => Info = info);
        Load(server.Client.Server.GetServerEndpointsAsync, ApplyEndpoints);
        return Task.CompletedTask;
    }

    /// <summary>Apply the editable HTTP/RTSP ports, then wait for the supervised server restart.</summary>
    /// <returns>The new direct HTTP address if it changed, otherwise <see langword="null"/>.</returns>
    public async Task<Uri?> SaveAsync(Func<Uri, Task<bool>>? navigateToNewAddress = null)
    {
        if (Server is not { } server || Endpoints is not { } current || !CanSaveSettings)
            return null;

        SaveError = null;
        SaveStatus = null;
        IsSavingSettings = true;
        IsRestarting = false;

        var oldHttpPort = ProtocolPort(current, StreamTransport.Http);
        var httpPortChanged = HttpPort != oldHttpPort;
        Uri? newDirectAddress = null;

        try
        {
            var response = await server.Client.Server.ChangeServerEndpointsAsync(new ServerEndpointsRequest
            {
                Protocols =
                [
                    new ServerProtocolRequest { Name = StreamTransport.Http, Port = (ushort)HttpPort },
                    new ServerProtocolRequest { Name = StreamTransport.Rtsp, Port = (ushort)RtspPort },
                    new ServerProtocolRequest { Name = StreamTransport.Rtmp, Port = (ushort)RtmpPort }
                ]
            }, _activationToken);

            ApplyEndpoints(response);
            IsRestarting = true;
            SaveStatus = "Порты сохранены. Ожидание перезапуска сервера…";

            if (httpPortChanged && server.Info.Address.Port == oldHttpPort)
            {
                newDirectAddress = ServerCatalog.NormalizeAddress(new UriBuilder(server.Info.Address)
                {
                    Port = HttpPort
                }.Uri);

                if (navigateToNewAddress is not null)
                {
                    if (!await navigateToNewAddress(newDirectAddress))
                        throw new TimeoutException("The server did not come back after the port change.");

                    SaveStatus = "Порты применены. Переход на новый адрес…";
                    return newDirectAddress;
                }

                _catalog.UpdateAddress(server, newDirectAddress);
            }

            Info = await WaitForRestartAsync(server.Client, _activationToken);
            ApplyEndpoints(await server.Client.Server.GetServerEndpointsAsync(_activationToken));
            SaveStatus = "Порты применены.";
            return newDirectAddress;
        }
        catch (OperationCanceledException) when (_activationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            SaveError = exception is TimeoutException
                ? UiError.Text(
                    "Сервер пока недоступен",
                    "Порты сохранены, но сервер пока недоступен. Проверьте состояние службы и адрес подключения.",
                    "server_restart_timeout")
                : UiError.FromException(exception);
            return null;
        }
        finally
        {
            IsRestarting = false;
            IsSavingSettings = false;
        }
    }

    protected override ValueTask OnDeactivatedAsync()
    {
        _activationToken = default;
        Info = null;
        Endpoints = null;
        HttpPort = 0;
        RtspPort = 0;
        RtmpPort = 0;
        SaveError = null;
        SaveStatus = null;
        IsSavingSettings = false;
        IsRestarting = false;
        return default;
    }

    private void ApplyEndpoints(ServerEndpointsResponse endpoints)
    {
        Endpoints = endpoints;
        HttpPort = ProtocolPort(endpoints, StreamTransport.Http);
        RtspPort = ProtocolPort(endpoints, StreamTransport.Rtsp);
        RtmpPort = ProtocolPort(endpoints, StreamTransport.Rtmp);
    }

    private static int ProtocolPort(ServerEndpointsResponse endpoints, StreamTransport protocol) =>
        endpoints.Protocols.FirstOrDefault(item => item.Name == protocol)?.Port ?? 0;

    private static bool IsValidPort(int port) => port is >= 1 and <= ushort.MaxValue;

    private static async Task<ServerInfoResponse> WaitForRestartAsync(NtStreamerClient client, CancellationToken ct)
    {
        // ServerController sends the HTTP response first, then stops the process after one second.
        await Task.Delay(TimeSpan.FromMilliseconds(1200), ct);
        var deadline = DateTimeOffset.UtcNow.AddSeconds(45);

        while (DateTimeOffset.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                return await client.Server.GetServerInfoAsync(ct);
            }
            catch (HttpRequestException)
            {
                // The supervisor is restarting the process; retry the new/current address.
            }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested)
            {
                // A connection attempt timed out while the server was down.
            }

            await Task.Delay(TimeSpan.FromMilliseconds(500), ct);
        }

        throw new TimeoutException("The server did not come back after the port change.");
    }
}
