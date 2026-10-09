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

/// <summary>
/// Страница канала: плеер, дорожки, подробности источника и подписчики. При открытии показывает
/// анимацию загрузки (<see cref="IsLoading"/>), собирает снимок канала в <see cref="Details"/> и
/// дальше раз в 3 с обновляет его без анимации.
/// </summary>
public sealed partial class ChannelViewModel : ServerPageViewModel<ChannelArgs>
{
    /// <summary>Page key: registration, menu icon (MainView.axaml), links.</summary>
    public const string PageKey = "channel";

    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(3);

    private readonly IPlayerFactory _playerFactory;

    // Кэш описания файла источника: id последнего запроса и его результат (null - файла нет или он удалён).
    private Guid _fileId;
    private UploadFileResponse? _sourceFile;

    private bool _playerSelected;

    public ChannelViewModel(IPlayerFactory playerFactory, ShellOverlayState shellState)
    {
        _playerFactory = playerFactory;
        ShellOverlayState = shellState;
    }

    /// <summary>Платформенный плеер; страница передаёт его в VideoPlayer вместе с источником.</summary>
    public IPlayerFactory PlayerFactory => _playerFactory;

    /// <summary>Общее состояние оболочки: плеер сообщает в него о полноэкранном режиме (back).</summary>
    public ShellOverlayState ShellOverlayState { get; }

    /// <summary>Есть ли на этой платформе плеер (иначе показывается заглушка).</summary>
    public bool PlayerSupported => _playerFactory.SupportedTransports.Count > 0;

    /// <summary>Анимация загрузки: показывается только пока нет первого снимка.</summary>
    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    /// <summary>Готовый к отображению снимок канала; null, пока не загружен.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDetails))]
    [NotifyCanExecuteChangedFor(nameof(EditCommand))]
    [NotifyPropertyChangedFor(nameof(HasTracks))]
    public partial ChannelDetails? Details { get; private set; }

    public bool HasDetails => Details is not null;
    public bool HasTracks => Details != null && Details.Tracks.Any();

    /// <summary>Выбранный платформенным плеером источник; null - потока нет или плеер не поддерживается.</summary>
    [ObservableProperty]
    public partial PlayerSource? Player { get; private set; }

    /// <summary>Открывает общий мастер с настройками текущего канала.</summary>
    [RelayCommand(CanExecute = nameof(HasDetails))]
    private void Edit()
    {
        Navigation.NavigateTo(ChannelWizard.EditChannelViewModel.PageKey, new ChannelArgs(Args.Path));
    }

    protected override async Task OnActivatedAsync(CancellationToken cancellationToken)
    {
        await LoadAsync(cancellationToken);
        await PollAsync(PollInterval, LoadAsync, cancellationToken);
    }

    /// <summary>
    /// Загружает снимок канала и метрики и собирает <see cref="Details"/>. Анимацию загрузки показывает
    /// только пока снимка ещё нет (первый запуск); фоновый поллинг обновляет данные молча.
    /// </summary>
    private async Task LoadAsync(CancellationToken ct)
    {
        var showLoading = Details is null;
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
                Details = null;
                Error = "Канал не найден";
                return;
            }

            ChannelMetricsResponse? metrics = await Api.Client.GetChannelMetricsAsync(Args.Path, ct);
            if (ct.IsCancellationRequested)
            {
                return;
            }

            await ApplySnapshotAsync(channel, metrics, ct);

            // Источник воспроизведения не меняется по ходу поллинга - выбираем его один раз.
            if (!_playerSelected)
            {
                await SelectPlayerAsync(ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception)
        {
            // Тихий сбой поллинга: следующий тик попробует снова.
        }
        finally
        {
            if (showLoading)
            {
                IsLoading = false;
            }
        }
    }

    private async Task ApplySnapshotAsync(ChannelInfoResponse channel, ChannelMetricsResponse? metrics,
        CancellationToken ct)
    {
        var tracks = (channel.Tracks ?? []).Select(TrackRow.From).ToList();
        string bitrate = FormatHelpers.FormatBitrate(metrics?.TotalBitrate ?? 0);

        // Строки источника собирает общий с мастером канала код: файл резолвим отдельно (см. ниже).
        UploadFileResponse? file = await ResolveSourceFileAsync(channel.Source, ct);
        IReadOnlyList<SourceRow> sourceRows = ChannelConfigSummary.Build(channel.Source, file, bitrate);
        IReadOnlyList<SubscriberMetricsResponse> subscribers = metrics?.Subscribers ?? [];

        Details = new ChannelDetails(tracks, sourceRows, subscribers);
        Error = null;
        Title = channel.Path;
    }

    private async Task SelectPlayerAsync(CancellationToken ct)
    {
        PlaybackOptionsResponse? options = await Api.Client.GetPlaybackOptionsAsync(Args.Path, ct);
        ServerEndpointsResponse endpoints = await Api.Client.GetServerEndpointsAsync(ct);

        // Плеер сам выбирает из всех кандидатов (включая MSE/Ws) тот, что умеет его платформа.
        Player = _playerFactory.Select(PlaybackSourceBuilder.Build(options, endpoints));
        _playerSelected = true;
    }

    /// <summary>
    /// Снимок файла источника из медиахранилища: <see cref="ChannelConfigSummary"/> умеет описать только
    /// то, что знает хранилище, а конфиг канала содержит лишь <see cref="FileSourceConfig.StorageFileId"/>.
    /// Резолв кэшируется по идентификатору - поллинг канала идёт каждые 3 с, и каждый раз тянуть файл
    /// через сеть незачем. Удалённый файл тоже остаётся в кэше как null, чтобы не спрашивать его снова.
    /// </summary>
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
            // Файл могли удалить: канал показываем без его описания и больше не спрашиваем.
            _sourceFile = null;
        }

        return _sourceFile;
    }

    protected override void OnDeactivated()
    {
        // Drop the snapshot while the page is hidden; it is reloaded on return. Clearing the source
        // makes VideoPlayer close the platform session (releases the subscriber slot).
        Details = null;
        Player = null;
        _playerSelected = false;
    }
}
