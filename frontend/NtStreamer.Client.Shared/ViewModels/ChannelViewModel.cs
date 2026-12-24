using CommunityToolkit.Mvvm.ComponentModel;
using NtStreamer.Client.Shared.Errors;
using NtStreamer.Client.Shared.Servers;
using NtStreamer.SDK.Problems;
using NtStreamer.SDK.Models.Responses;
using NtStreamer.SDK.Realtime;
using NtStreamer.SDK.Models;
using NtStreamer.Client.Shared.Formatting;

namespace NtStreamer.Client.Shared.ViewModels;

public sealed partial class ChannelViewModel(ServerCatalog catalog) : ServerViewModelBase(catalog)
{
    [ObservableProperty] public partial string ChannelPath { get; set; } = "";
    [ObservableProperty] public partial bool Enabled { get; set; }
    [ObservableProperty] public partial bool IsLive { get; set; }
    [ObservableProperty] public partial ChannelMetricsResponse? Metrics { get; private set; }

    [ObservableProperty] public partial SourceConfig? Source { get; set; }
    [ObservableProperty] public partial UploadFileResponse? File { get; private set; }
    [ObservableProperty] public partial PlaybackOptionsResponse? PlaybackOptions { get; private set; }
    [ObservableProperty] public partial ServerEndpointsResponse? Endpoints { get; private set; }
    [ObservableProperty] public partial string PlayerStatus { get; private set; } = "Подключение";
    [ObservableProperty] public partial string? PlayerError { get; private set; }
    [ObservableProperty] public partial string PlayerAudioState { get; private set; } = "loading";
    [ObservableProperty] public partial string PlayerVideoState { get; private set; } = "loading";
    [ObservableProperty] public partial bool PlayerMuted { get; private set; }
    [ObservableProperty] public partial double PlayerVolume { get; private set; } = 0.75;
    [ObservableProperty] public partial bool PlayerFullscreen { get; private set; }
    [ObservableProperty] public partial bool IsDeleting { get; private set; }
    [ObservableProperty] public partial UiError? DeleteError { get; private set; }

    public IReadOnlyList<PlaybackLinkInfo> Links => PlaybackLinks.Build(PlaybackOptions, Endpoints);

    partial void OnChannelPathChanged(string value) => ArgumentChanged();
    partial void OnEnabledChanged(bool value) => ArgumentChanged();
    partial void OnIsLiveChanged(bool value) => ArgumentChanged();
    partial void OnSourceChanged(SourceConfig? value) => ArgumentChanged();

    public void UpdatePlayerState(
        string status,
        string? error,
        string audioState,
        string videoState,
        bool muted,
        double volume,
        bool fullscreen)
    {
        PlayerStatus = status;
        PlayerError = error;
        PlayerAudioState = audioState;
        PlayerVideoState = videoState;
        PlayerMuted = muted;
        PlayerVolume = Math.Clamp(volume, 0, 1);
        PlayerFullscreen = fullscreen;
    }

    public async Task<bool> DeleteAsync()
    {
        if (Server is not { } server || string.IsNullOrWhiteSpace(ChannelPath))
            return false;

        IsDeleting = true;
        DeleteError = null;
        try
        {
            var removed = await server.Client.Channels.RemoveSourceAsync(ChannelPath);
            if (!removed)
            {
                DeleteError = new UiError(
                    "Канал не найден",
                    "Канал уже удалён или не найден.",
                    ApiProblemCodes.ChannelNotFound,
                    Status: 404);
            }
            return removed;
        }
        catch (Exception exception)
        {
            DeleteError = UiError.FromException(exception);
            return false;
        }
        finally
        {
            IsDeleting = false;
        }
    }

    protected override async Task OnActivatedAsync(ServerSession server, CancellationToken ct)
    {
        DeleteError = null;
        IsDeleting = false;
        PlayerStatus = "Подключение";
        PlayerError = null;
        PlayerAudioState = "loading";
        PlayerVideoState = "loading";
        PlayerMuted = false;
        PlayerVolume = 0.75;
        PlayerFullscreen = false;

        if (Source is FileSourceConfig { StorageFileId: { } fileId })
            Load(token => server.Client.Storage.GetStorageFileAsync(fileId, token), file => File = file);
        var path = ChannelPath;
        if (!string.IsNullOrWhiteSpace(path))
        {
            Load(token => server.Client.Channels.GetPlaybackOptionsAsync(path, token), options => PlaybackOptions = options ?? new PlaybackOptionsResponse());
            Load(server.Client.Server.GetServerEndpointsAsync, endpoints => Endpoints = endpoints);
        }
        if (!Enabled || string.IsNullOrWhiteSpace(ChannelPath))
            return;
        var onUi = CaptureUi();
        var step = BeginLoad();
        Track(await server.Client.Realtime.MetricChannel.SubscribeDetailAsync(path, update => onUi(() =>
        {
            if (update.Data.ChannelPath != path)
                return;
            Metrics = update.Data;
            step.Complete();
        }), interval: TimeSpan.FromSeconds(2), onError: error => onUi(() =>
        {
            ReportError(error);
            step.Complete();
        })));
    }

    protected override ValueTask OnDeactivatedAsync()
    {
        Metrics = null;
        File = null;
        PlaybackOptions = null;
        Endpoints = null;
        PlayerStatus = "Подключение";
        PlayerError = null;
        PlayerAudioState = "loading";
        PlayerVideoState = "loading";
        return default;
    }
}
