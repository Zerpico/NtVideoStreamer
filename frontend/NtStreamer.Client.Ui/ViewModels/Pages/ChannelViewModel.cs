using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NtStreamer.Client.Core.Abstractions;
using NtStreamer.Client.Core.Helpers;
using NtStreamer.Client.Core.Models.Channels;
using NtStreamer.Client.Core.Models.Playback;
using NtStreamer.Client.Core.Services;
using NtStreamer.Client.Ui.Abstractions;
using NtStreamer.SDK.Models;
using NtStreamer.SDK.Models.Responses;
using NtStreamer.SDK.Realtime;

namespace NtStreamer.Client.Ui.ViewModels.Pages;

public sealed partial class ChannelViewModel : ServerPageViewModel<ChannelArgs>
{
    private readonly IPlayerFactory _playerFactory;
    private readonly IClipboardService _clipboard;
    private readonly IUiDispatcher _ui;

    private IDisposable? _channelsSubscription;
    private CancellationToken _activeToken;
    private int _subscriptionGeneration;
    private Guid _fileId;
    private UploadFileResponse? _sourceFile;

    private bool _playerSelected;
    private bool _playbackLoaded;
    private bool _wasActive;

    public ChannelViewModel(
        IPlayerFactory playerFactory,
        ShellOverlayState shellState,
        IClipboardService clipboard,
        IUiDispatcher ui)
    {
        _playerFactory = playerFactory;
        _clipboard = clipboard;
        _ui = ui;
        ShellOverlayState = shellState;
    }

    public IPlayerFactory PlayerFactory => _playerFactory;

    public ShellOverlayState ShellOverlayState { get; }

    public bool PlayerSupported => _playerFactory.SupportedTransports.Count > 0;

    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    public partial bool IsEnabled { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    public partial bool IsStreaming { get; private set; }

    public string StatusText => !IsEnabled ? "Выключен" : IsStreaming ? "Транслируется" : "Ожидание потока";

    [RelayCommand]
    private async Task ToggleAsync()
    {
        CancellationToken ct = ActivationToken;
        bool wasEnabled = IsEnabled;
        try
        {
            bool changed = wasEnabled
                ? await Api.Client.DisableChannelAsync(Args.Path, ct)
                : await Api.Client.EnableChannelAsync(Args.Path, ct);
            if (ct.IsCancellationRequested)
                return;

            if (changed)
                Notifications.Success(wasEnabled ? "Канал выключен" : "Канал включён", Args.Path);
            else
                Notifications.Error("Не удалось изменить состояние канала", Args.Path);

            await LoadAsync(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            Notifications.Error("Не удалось изменить состояние канала", exception.Message);
            OnPropertyChanged(nameof(IsEnabled));
        }
    }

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
        try
        {
            if (await _clipboard.SetTextAsync(link.Url))
                Notifications.Success("Ссылка скопирована", link.Url);
            else
                Notifications.Error("Не удалось скопировать ссылку", "Буфер обмена недоступен.");
        }
        catch (Exception exception)
        {
            Notifications.Error("Не удалось скопировать ссылку", exception.Message);
        }
    }

    protected override async Task OnActivatedAsync(CancellationToken cancellationToken)
    {
        _activeToken = cancellationToken;
        int generation = ++_subscriptionGeneration;

        await LoadAsync(cancellationToken);

        // Пока грузили канал, страницу могли закрыть: не оставляем живую подписку.
        if (generation != _subscriptionGeneration || !IsActive)
            return;

        IDisposable subscription = await Api.Client.Realtime.Channel.SubscribeAsync(
            OnChannelChanged, OnReconnected, cancellationToken);

        if (generation != _subscriptionGeneration || !IsActive)
        {
            subscription.Dispose();
            return;
        }

        _channelsSubscription = subscription;

    }

    private void OnChannelChanged(ChannelChangedEvent change)
    {
        _ui.Post(() => ApplyChannelChange(change));
    }

    private void ApplyChannelChange(ChannelChangedEvent change)
    {
        if (!IsActive)
        {
            return;
        }

        bool affects = change.Path.Equals(Args.Path, StringComparison.OrdinalIgnoreCase)
                       || (change.PreviousPath is { } previous
                           && previous.Equals(Args.Path, StringComparison.OrdinalIgnoreCase));

        if (affects)
        {
            _ = ReloadAsync();
        }
    }

    private void OnReconnected()
    {
        _ui.Post(() =>
        {
            if (IsActive)
            {
                _ = ReloadAsync();
            }
        });
    }

    private async Task ReloadAsync()
    {
        try
        {
            await LoadAsync(_activeToken);
        }
        catch (OperationCanceledException)
        {
        }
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

            IsEnabled = channel.Enabled;
            IsStreaming = channel.Enabled && channel.IsActive;
            Tracks = IsStreaming ? (channel.Tracks ?? []).Select(TrackSummary.From).ToList() : [];
            Source = ChannelSourceSummary.Build(channel.Source, file);
            Title = channel.Path;
            Error = null;

            await EnsurePlaybackAsync(channel, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            System.Diagnostics.Trace.TraceError($"{GetType().Name} load failed: {exception}");
            Notifications.Error("Не удалось загрузить канал", exception.Message);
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
        if (!active)
        {
            StopPlayback();
            return;
        }

        if (_playbackLoaded && _wasActive)
        {
            return;
        }

        PlaybackOptionsResponse? options = await Api.Client.GetPlaybackOptionsAsync(Args.Path, ct);
        ServerEndpointsResponse endpoints = await Api.Client.GetServerEndpointsAsync(ct);

        Links = PlaybackSourceBuilder.BuildExternalLinks(options, endpoints);

        if (!_playerSelected)
        {
            PlaybackPlan plan = PlaybackCandidateSelector.Build(options, Api.BaseAddress, endpoints);
            Player = _playerFactory.Select(plan);
            _playerSelected = Player is not null;

            PlayerPlaceholder = Player is not null
                ? "Поток недоступен"
                : plan.IsEmpty
                    ? "Сервер не предлагает способов воспроизведения"
                    : "Кодек не поддерживается";
        }

        _playbackLoaded = true;
        _wasActive = true;
    }

    private void StopPlayback()
    {
        Links = [];
        Player = null;
        PlayerPlaceholder = "Канал не запущен";
        _playerSelected = false;
        _playbackLoaded = false;
        _wasActive = false;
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
        IsEnabled = false;
        IsStreaming = false;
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
        _subscriptionGeneration++;
        _channelsSubscription?.Dispose();
        _channelsSubscription = null;
        _activeToken = CancellationToken.None;
        Clear();
    }
}
