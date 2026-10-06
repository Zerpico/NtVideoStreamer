using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NtStreamer.Client.Ui.Abstractions;
using NtStreamer.Client.Ui.Helpers;
using NtStreamer.Client.Ui.Models;
using NtStreamer.Client.Ui.Services;
using NtStreamer.SDK.Models;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Client.Ui.ViewModels.Pages;

/// <summary>
/// Страница канала: источник, дорожки, метрики (битрейт/подписчики, поллинг 3 с) и внешние ссылки
/// воспроизведения. Плеер на страницу добавляется в UI. Переключение вкл/выкл и удаление канала
/// с подтверждением.
/// </summary>
public sealed partial class ChannelViewModel : ServerPageViewModel<ChannelArgs>
{
    /// <summary>Page key: registration, menu icon (MainView.axaml), links.</summary>
    public const string PageKey = "channel";

    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(3);

    private readonly IDialogService _dialogs;
    private readonly IPlayerFactory _playerFactory;

    public ChannelViewModel(IDialogService dialogs, IPlayerFactory playerFactory, ShellOverlayState shellState)
    {
        _dialogs = dialogs;
        _playerFactory = playerFactory;
        ShellOverlayState = shellState;
    }

    /// <summary>Платформенный плеер; страница передаёт его в VideoPlayer вместе с источником.</summary>
    public IPlayerFactory PlayerFactory => _playerFactory;

    /// <summary>Общее состояние оболочки: плеер сообщает в него о полноэкранном режиме (back).</summary>
    public ShellOverlayState ShellOverlayState { get; }

    /// <summary>Есть ли на этой платформе плеер (иначе показывается заглушка).</summary>
    public bool PlayerSupported => _playerFactory.SupportedTransports.Count > 0;

    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    [ObservableProperty]
    public partial ChannelInfoResponse? Channel { get; private set; }

    [ObservableProperty]
    public partial string Bitrate { get; private set; } = "-";

    [ObservableProperty]
    public partial int SubscriberCount { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<SubscriberMetricsResponse> Subscribers { get; private set; } = [];

    /// <summary>Внешние ссылки воспроизведения (RTSP и т.п.).</summary>
    [ObservableProperty]
    public partial IReadOnlyList<ChannelLink> Links { get; private set; } = [];

    /// <summary>Выбранный платформенным плеером источник; null - потока нет или плеер не поддерживается.</summary>
    [ObservableProperty]
    public partial PlayerSource? Player { get; private set; }

    /// <summary>Подпись источника: файл хранилища (имя, размер) или генератор.</summary>
    [ObservableProperty]
    public partial string SourceSummary { get; private set; } = "-";

    /// <summary>Подпись транскодирования источника.</summary>
    [ObservableProperty]
    public partial string TranscodingSummary { get; private set; } = "-";

    public bool IsEnabled => Channel?.Enabled ?? false;

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync(CancellationToken.None, isExplicit: true);

    [RelayCommand]
    private async Task ToggleAsync()
    {
        try
        {
            var changed = Channel?.Enabled == true
                ? await Api.Client.DisableChannelAsync(Args.Path)
                : await Api.Client.EnableChannelAsync(Args.Path);
            if (changed)
            {
                Notifications.Success(Channel?.Enabled == true ? "Канал выключен" : "Канал включён", Args.Path);
                await LoadChannelAsync(CancellationToken.None);
            }
        }
        catch (Exception e)
        {
            Notifications.Error("Не удалось изменить состояние канала", e.Message);
        }
    }

    /// <summary>Delete the channel after the user confirms it in a dialog.</summary>
    [RelayCommand]
    private async Task DeleteAsync()
    {
        /* if (await _dialogs.ConfirmAsync(
                 "Удалить канал",
                 $"Удалить канал «{Args.Path}»? Источник будет остановлен.",
                 "Удалить",
                 CancellationToken.None))
             await DeleteConfirmedAsync();
        */
        Notifications.Info("Некоторый текст уведомления", "heeelo");
    }

    protected override async Task OnActivatedAsync(CancellationToken cancellationToken)
    {
        Title = Args.Path;
        await LoadAsync(cancellationToken, isExplicit: true);

        using var timer = new PeriodicTimer(PollInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken))
                await LoadMetricsAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private async Task LoadAsync(CancellationToken ct, bool isExplicit)
    {
        IsLoading = true;
        try
        {
            await LoadChannelAsync(ct);

            var channel = Channel;
            if (channel is null)
            {
                Error = "Канал не найден";
                Notifications.Error("Канал не найден", Args.Path);
                return;
            }

            var metrics = await Api.Client.GetChannelMetricsAsync(Args.Path, ct);
            if (ct.IsCancellationRequested)
                return;
            ApplyMetrics(metrics);

            if (isExplicit)
                await LoadLinksAsync(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception e)
        {
            // Тихий сбой поллинга; громкая ошибка - только по явному действию пользователя.
            if (isExplicit)
                Notifications.Error("Не удалось загрузить канал", e.Message);
        }
        finally
        {
            IsLoading = false;
        }
    }

    private async Task LoadChannelAsync(CancellationToken ct)
    {
        var channel = await Api.Client.GetChannelAsync(Args.Path, ct);
        if (channel is null)
        {
            Channel = null;
            SourceSummary = "-";
            TranscodingSummary = "-";
            return;
        }

        Channel = channel;
        Error = null;
        SourceSummary = await SourceSummaryAsync(channel, ct);
        TranscodingSummary = BuildTranscodingSummary(channel.Source);
        Title = channel.Path;
    }

    private async Task LoadMetricsAsync(CancellationToken ct)
    {
        try
        {
            ApplyMetrics(await Api.Client.GetChannelMetricsAsync(Args.Path, ct));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception)
        {
            // Тихий сбой поллинга метрик.
        }
    }

    private void ApplyMetrics(ChannelMetricsResponse? metrics)
    {
        if (metrics is null)
            return;

        Bitrate = FormatHelpers.FormatBitrate(metrics.TotalBitrate);
        SubscriberCount = metrics.Subscribers.Count;
        Subscribers = metrics.Subscribers;
    }

    private async Task LoadLinksAsync(CancellationToken ct)
    {
        var options = await Api.Client.GetPlaybackOptionsAsync(Args.Path, ct);
        var endpoints = await Api.Client.GetServerEndpointsAsync(ct);

        var links = new List<ChannelLink>();
        if (options is not null)
        {
            foreach (var option in options.Options)
            {
                if (option.Transport == StreamTransport.Ws)
                    continue;

                var protocol = endpoints.Protocols.FirstOrDefault(p => p.Name == option.Transport);
                if (protocol is null || string.IsNullOrEmpty(protocol.Scheme))
                    continue;

                links.Add(new ChannelLink(
                    option.Transport,
                    option.Transport.ToString().ToUpperInvariant(),
                    $"{protocol.Scheme}://{endpoints.Host}:{protocol.Port}{option.Path}"));
            }
        }
        Links = links;

        // Плеер сам выбирает из всех кандидатов (включая MSE/Ws) тот, что умеет его платформа.
        Player = _playerFactory.Select(PlaybackSourceBuilder.Build(options, endpoints));
    }

    private async Task<string> SourceSummaryAsync(ChannelInfoResponse channel, CancellationToken ct)
    {
        return channel.Source switch
        {
            FileSourceConfig f => await FileSourceSummaryAsync(f, ct),
            GeneratorSourceConfig g =>
                $"Генератор · {g.Width}×{g.Height} @ {g.Fps} fps · {SourceConfigDisplay.GetPatternLabel(g.Pattern)}",
            _ => "-"
        };
    }

    private async Task<string> FileSourceSummaryAsync(FileSourceConfig source, CancellationToken ct)
    {
        if (source.StorageFileId is { } id)
        {
            try
            {
                if (await Api.Client.GetStorageFileAsync(id, ct) is { } file)
                    return $"Файл хранилища · {file.Filename} · {FormatHelpers.FormatBytes(file.Length)}";
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception)
            {
                // Файл могли удалить; показываем путь из конфигурации.
            }
        }
        return string.IsNullOrWhiteSpace(source.FilePath) ? "Файл" : $"Файл · {source.FilePath}";
    }

    private static string BuildTranscodingSummary(SourceConfig? source)
    {
        if (source is not FileSourceConfig file || file.Transcoding is null)
            return "без транскодирования";

        var parts = new List<string>();
        if (file.Transcoding.Video is { } video)
        {
            var spec = CodecDisplay.GetName(video.Codec);
            if (video.Width is > 0 && video.Height is > 0)
                spec += $" {video.Width}×{video.Height}";
            if (video.Bitrate is > 0)
                spec += $" {FormatHelpers.FormatBitrate(video.Bitrate.Value)}";
            parts.Add(spec);
        }
        if (file.Transcoding.Audio is { } audio)
        {
            var spec = CodecDisplay.GetName(audio.Codec);
            if (audio.Bitrate is > 0)
                spec += $" {FormatHelpers.FormatBitrate(audio.Bitrate.Value)}";
            parts.Add(spec);
        }
        if (file.Transcoding.Filters is { Count: > 0 } filters)
            parts.Add($"{filters.Count} фильтр(а)");

        return parts.Count > 0 ? string.Join(" · ", parts) : "без транскодирования";
    }

    private async Task DeleteConfirmedAsync()
    {
        try
        {
            var removed = await Api.Client.RemoveSourceAsync(Args.Path);
            if (removed)
            {
                Notifications.Success("Канал удалён", Args.Path);
                Navigation.NavigateTo(ChannelsViewModel.PageKey);
            }
        }
        catch (Exception e)
        {
            Notifications.Error("Не удалось удалить канал", e.Message);
        }
    }

    protected override void OnDeactivated()
    {
        // Drop the snapshot while the page is hidden; it is reloaded on return. Clearing the source
        // makes VideoPlayer close the platform session (releases the subscriber slot).
        Channel = null;
        Subscribers = [];
        Links = [];
        Player = null;
    }
}
