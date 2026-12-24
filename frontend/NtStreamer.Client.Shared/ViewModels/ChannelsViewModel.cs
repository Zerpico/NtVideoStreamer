using CommunityToolkit.Mvvm.ComponentModel;
using NtStreamer.Client.Shared.Servers;
using NtStreamer.SDK.Models.Responses;
using NtStreamer.SDK.Realtime;

namespace NtStreamer.Client.Shared.ViewModels;

public sealed partial class ChannelsViewModel(ServerCatalog catalog) : ServerViewModelBase(catalog)
{
    private readonly List<ChannelChangedEvent> _pendingChanges = [];
    private bool _refreshing;

    [ObservableProperty]
    public partial IReadOnlyList<ChannelInfoResponse>? Channels { get; private set; }

    [ObservableProperty]
    public partial string Search { get; set; } = "";

    [ObservableProperty]
    public partial string? SelectedPath { get; set; }

    public IReadOnlyList<ChannelInfoResponse> Visible => Channels is null ? []
        : Channels.Where(c => c.Path.Contains(Search.Trim(), StringComparison.OrdinalIgnoreCase)).ToArray();

    public ChannelInfoResponse? Selected => Channels?.FirstOrDefault(c => c.Path == SelectedPath);
    public bool SelectedMissing => Channels is not null && SelectedPath is not null && Selected is null;

    protected override async Task OnActivatedAsync(ServerSession server, CancellationToken ct)
    {
        var onUi = CaptureUi();
        void Reload()
        {
            if (_refreshing)
                return;
            _refreshing = true;
            _pendingChanges.Clear();
            Load(async token =>
            {
                try
                {
                    return await server.Client.Channels.GetChannelsAsync(token);
                }
                catch
                {
                    onUi(() =>
                    {
                        _refreshing = false;
                        _pendingChanges.Clear();
                    });
                    throw;
                }
            }, channels =>
            {
                foreach (var change in _pendingChanges)
                    channels = ChannelChanges.Apply(channels, change);
                _pendingChanges.Clear();
                _refreshing = false;
                Channels = channels;
            });
        }

        Track(await server.Client.Realtime.Channel.SubscribeAsync(change => onUi(() =>
        {
            if (_refreshing)
                _pendingChanges.Add(change);
            if (Channels is not null)
                Channels = ChannelChanges.Apply(Channels, change);
        }), onReconnected: () => onUi(Reload), ct));
        if (!ct.IsCancellationRequested)
            Reload();
    }

    protected override ValueTask OnDeactivatedAsync()
    {
        Channels = null;
        _pendingChanges.Clear();
        _refreshing = false;
        Search = "";
        return default;
    }
}
