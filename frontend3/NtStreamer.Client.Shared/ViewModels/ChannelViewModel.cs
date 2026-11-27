using CommunityToolkit.Mvvm.ComponentModel;
using NtStreamer.Client.Shared.Servers;
using NtStreamer.SDK.Models.Responses;
using NtStreamer.SDK.Realtime;
using NtStreamer.SDK.Models;
using NtStreamer.Client.Shared.Formatting;

namespace NtStreamer.Client.Shared.ViewModels;

public sealed partial class ChannelViewModel(ServerCatalog catalog) : ServerViewModelBase(catalog)
{
    [ObservableProperty] public partial string ChannelPath { get; set; } = "";
    [ObservableProperty] public partial bool Enabled { get; set; }
    [ObservableProperty] public partial ChannelMetricsResponse? Metrics { get; private set; }

    [ObservableProperty] public partial SourceConfig? Source { get; set; }
    [ObservableProperty] public partial UploadFileResponse? File { get; private set; }
    [ObservableProperty] public partial PlaybackOptionsResponse? PlaybackOptions { get; private set; }
    [ObservableProperty] public partial ServerEndpointsResponse? Endpoints { get; private set; }

    public IReadOnlyList<PlaybackLinkInfo> Links => PlaybackLinks.Build(PlaybackOptions, Endpoints);

    partial void OnChannelPathChanged(string value) => ArgumentChanged();
    partial void OnEnabledChanged(bool value) => ArgumentChanged();
    partial void OnSourceChanged(SourceConfig? value) => ArgumentChanged();

    protected override async Task OnActivatedAsync(ServerSession server, CancellationToken ct)
    {
        if (Source is FileSourceConfig { StorageFileId: { } fileId })
            Load(token => server.Client.GetStorageFileAsync(fileId, token), file => File = file);
        var path = ChannelPath;
        if (!string.IsNullOrWhiteSpace(path))
        {
            Load(token => server.Client.GetPlaybackOptionsAsync(path, token), options => PlaybackOptions = options);
            Load(server.Client.GetServerEndpointsAsync, endpoints => Endpoints = endpoints);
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
        return default;
    }
}
