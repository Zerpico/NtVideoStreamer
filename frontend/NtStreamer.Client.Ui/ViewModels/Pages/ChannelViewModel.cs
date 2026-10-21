using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NtStreamer.Client.Core.Helpers;
using NtStreamer.Client.Core.Models.Channels;
using NtStreamer.Client.Core.Models.Playback;
using NtStreamer.Client.Core.Services;
using NtStreamer.Client.Ui.Abstractions;
using NtStreamer.SDK.Models;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Client.Ui.ViewModels.Pages;

public sealed partial class ChannelViewModel : ServerPageViewModel<ChannelArgs>
{
    public const string PageKey = "channel";

    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(3);

    private readonly IPlayerFactory _playerFactory;
    private readonly IClipboardService _clipboard;

    private Guid _fileId;
    private UploadFileResponse? _sourceFile;

    private bool _playerSelected;
    private bool _playbackLoaded;
    private bool _wasActive;

    public ChannelViewModel(IPlayerFactory playerFactory, ShellOverlayState shellState, IClipboardService clipboard)
    {
        _playerFactory = playerFactory;
        _clipboard = clipboard;
        ShellOverlayState = shellState;
    }

    public IPlayerFactory PlayerFactory => _playerFactory;

    public ShellOverlayState ShellOverlayState { get; }

    public bool PlayerSupported => _playerFactory.SupportedTransports.Count > 0;

    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<TrackSummary> Tracks { get; private set; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(EditCommand))]
    public partial ChannelSource? Source { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<PlaybackLink> Links { get; private set; } = [];

    [ObservableProperty]
    public partial PlaybackPlan? Player { get; private set; }

    [ObservableProperty]
    public partial string PlayerPlaceholder { get; private set; } = "Поток недоступен";

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void Edit()
    {
        Navigation.NavigateTo(ChannelWizard.EditChannelViewModel.PageKey, new ChannelArgs(Args.Path));
    }

    private bool CanEdit() => Source is not null;

    [RelayCommand]
    private async Task CopyLinkAsync(PlaybackLink link)
    {
        await _clipboard.SetTextAsync(link.Url);
        Notifications.Success("Ссылка скопирована", link.Url);
    }

    protected override async Task OnActivatedAsync(CancellationToken cancellationToken)
    {
        await LoadAsync(cancellationToken);
        await PollAsync(PollInterval, LoadAsync, cancellationToken);
    }

    private async Task LoadAsync(CancellationToken ct)
    {
        var showLoading = Source is null;
        if (showLoading)
        {
            IsLoading = true;
        }

        try
        {
            ChannelInfoResponse? channel = await Api.Client.GetChannelAsync(Args.Path, ct);
            if (ct.IsCancellationRequested)
            {
                return;
            }

            if (channel is null)
            {
                Clear();
                Error = "Канал не найден";
                return;
            }

            UploadFileResponse? file = await ResolveSourceFileAsync(channel.Source, ct);
            if (ct.IsCancellationRequested)
            {
                return;
            }

            Tracks = (channel.Tracks ?? []).Select(TrackSummary.From).ToList();
            Source = ChannelSourceSummary.Build(channel.Source, file);
            Title = channel.Path;
            Error = null;

            await EnsurePlaybackAsync(channel, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception)
        {
        }
        finally
        {
            if (showLoading)
            {
                IsLoading = false;
            }
        }
    }

    private async Task EnsurePlaybackAsync(ChannelInfoResponse channel, CancellationToken ct)
    {
        bool active = channel.Enabled && channel.IsActive;
        if (_playbackLoaded && (!active || _wasActive))
        {
            _wasActive = active;
            return;
        }

        PlaybackOptionsResponse? options = await Api.Client.GetPlaybackOptionsAsync(Args.Path, ct);
        ServerEndpointsResponse endpoints = await Api.Client.GetServerEndpointsAsync(ct);

        Links = PlaybackSourceBuilder.BuildExternalLinks(options, endpoints);

        if (!_playerSelected)
        {
            PlaybackPlan plan = PlaybackCandidateSelector.Build(options, endpoints);
            Player = _playerFactory.Select(plan);
            _playerSelected = Player is not null;

            PlayerPlaceholder = Player is not null
                ? "Поток недоступен"
                : !active
                    ? "Канал не запущен"
                    : plan.IsEmpty
                        ? "Сервер не предлагает способов воспроизведения"
                        : "Кодек не поддерживается";
        }

        _playbackLoaded = true;
        _wasActive = active;
    }

    private async Task<UploadFileResponse?> ResolveSourceFileAsync(SourceConfig? source, CancellationToken ct)
    {
        Guid? id = (source as FileSourceConfig)?.StorageFileId;
        if (id is null)
        {
            _fileId = Guid.Empty;
            return _sourceFile = null;
        }

        if (id == _fileId)
        {
            return _sourceFile;
        }

        _fileId = id.Value;
        try
        {
            _sourceFile = await Api.Client.GetStorageFileAsync(id.Value, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            _sourceFile = null;
        }

        return _sourceFile;
    }

    private void Clear()
    {
        Source = null;
        Tracks = [];
        Links = [];
        Player = null;
        PlayerPlaceholder = "Поток недоступен";
        _playerSelected = false;
        _playbackLoaded = false;
        _wasActive = false;
    }

    protected override void OnDeactivated()
    {
        Clear();
    }
}
