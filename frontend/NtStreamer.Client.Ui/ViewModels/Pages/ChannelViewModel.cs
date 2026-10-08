using CommunityToolkit.Mvvm.ComponentModel;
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
    [NotifyPropertyChangedFor(nameof(HasTracks))]
    public partial ChannelDetails? Details { get; private set; }

    public bool HasDetails => Details is not null;
    public bool HasTracks => Details != null && Details.Tracks.Any();

    /// <summary>Выбранный платформенным плеером источник; null - потока нет или плеер не поддерживается.</summary>
    [ObservableProperty]
    public partial PlayerSource? Player { get; private set; }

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
        var bitrate = FormatHelpers.FormatBitrate(metrics?.TotalBitrate ?? 0);
        IReadOnlyList<SourceRow> sourceRows = await BuildSourceRowsAsync(channel, bitrate, ct);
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
    /// Подробности источника построчно: тип, сам источник (имя + его дорожки), средний битрейт и
    /// параметры транскодирования. Строка «Источник» имеет единый вид для любого типа: заголовок
    /// (имя файла / паттерн генератора / имя камеры) и по строке на каждую исходную дорожку с
    /// цветным кодеком и приглушёнными деталями (см. <see cref="SourceRow"/>).
    /// </summary>
    private async Task<IReadOnlyList<SourceRow>> BuildSourceRowsAsync(
        ChannelInfoResponse channel, string bitrate, CancellationToken ct)
    {
        var rows = new List<SourceRow>
        {
            SourceRow.Text("Тип источника", SourceConfigDisplay.GetSourceTypeLabel(channel.Source)),
            await BuildSourceRowAsync(channel.Source, ct),
            SourceRow.Text("Битрейт", bitrate),
            BuildTranscodingRow((channel.Source as FileSourceConfig)?.Transcoding)
        };
        return rows;
    }

    private async Task<SourceRow> BuildSourceRowAsync(SourceConfig? source, CancellationToken ct)
    {
        return source switch
        {
            FileSourceConfig file => await FileRowAsync(file, ct),
            GeneratorSourceConfig generator => new SourceRow("Источник", BuildGeneratorLines(generator)),
            _ => new SourceRow("Источник", [new ValueLine([new CellSpan("-", CellTone.Muted)])])
        };
    }

    private async Task<SourceRow> FileRowAsync(FileSourceConfig source, CancellationToken ct)
    {
        if (source.StorageFileId is { } id)
        {
            try
            {
                if (await Api.Client.GetStorageFileAsync(id, ct) is { } file)
                {
                    return new SourceRow("Источник", BuildFileLines(file));
                }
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

        var path = string.IsNullOrWhiteSpace(source.FilePath) ? "-" : source.FilePath;
        return new SourceRow("Источник", [TitleLine(path)]);
    }

    private static IReadOnlyList<ValueLine> BuildFileLines(UploadFileResponse file)
    {
        var summary = new List<string>
        {
            !string.IsNullOrWhiteSpace(file.MediaInfo?.Bitrate)
                ? file.MediaInfo!.Bitrate
                : FormatHelpers.FormatBytes(file.Length)
        };

        if (file.MediaInfo is { DurationMs: > 0 })
        {
            summary.Add(FormatHelpers.FormatDuration(file.MediaInfo.DurationMs));
        }

        var lines = new List<ValueLine> { TitleLine(file.Filename, string.Join(" · ", summary)) };
        if (file.MediaInfo is { Streams.Count: > 0 } info)
        {
            lines.AddRange(info.Streams.Select(TrackLine));
        }

        return lines;
    }

    private static IReadOnlyList<ValueLine> BuildGeneratorLines(GeneratorSourceConfig generator)
    {
        var codec = generator.VideoCodec is { } c ? c.ToString() : "raw";
        return
        [
            TitleLine(SourceConfigDisplay.GetPatternLabel(generator.Pattern)),
            TrackLine(CellTone.Video, codec,
                FormatHelpers.FormatResolution(generator.Width, generator.Height),
                FormatHelpers.FormatFrameRate(generator.Fps))
        ];
    }

    private static SourceRow BuildTranscodingRow(TranscodingConfig? transcoding)
    {
        if (transcoding?.Video is null && transcoding?.Audio is null)
        {
            return new SourceRow("Перекодирование", [new ValueLine([new CellSpan("нет", CellTone.Muted)])]);
        }

        var lines = new List<ValueLine>();
        if (transcoding.Video is { } video)
        {
            var details = new List<string>();
            if (video.Width is > 0 && video.Height is > 0)
            {
                details.Add(FormatHelpers.FormatResolution(video.Width.Value, video.Height.Value));
            }

            if (video.Bitrate is > 0)
            {
                details.Add(FormatHelpers.FormatBitrate(video.Bitrate.Value));
            }

            lines.Add(TrackLine(CellTone.Video, video.Codec.ToString(), [.. details]));
        }

        if (transcoding.Audio is { } audio)
        {
            var details = new List<string>
            {
                FormatHelpers.FormatSampleRate(audio.SampleRate), FormatHelpers.FormatChannels(audio.Channels)
            };
            if (audio.Bitrate is > 0)
            {
                details.Add(FormatHelpers.FormatBitrate(audio.Bitrate.Value));
            }

            lines.Add(TrackLine(CellTone.Audio, audio.Codec.ToString(), [.. details]));
        }

        if (transcoding.Filters is { Count: > 0 } filters)
        {
            lines.Add(new ValueLine([new CellSpan($"+{filters.Count} фильтр(а)", CellTone.Muted)]));
        }

        return new SourceRow("Перекодирование", lines);
    }

    /// <summary>Заголовочная строка значения: жирное имя и, опционально, приглушённое описание справа.</summary>
    private static ValueLine TitleLine(string name, string? summary = null)
    {
        var spans = new List<CellSpan> { new(name, CellTone.Strong) };
        if (!string.IsNullOrWhiteSpace(summary))
        {
            spans.Add(new CellSpan(summary, CellTone.Muted));
        }

        return new ValueLine(spans);
    }

    /// <summary>Строка одной дорожки источника: цветной кодек (видео/аудио) и приглушённые детали.</summary>
    private static ValueLine TrackLine(CellTone tone, string codec, params string[] details)
    {
        var spans = new List<CellSpan> { new(codec, tone) };
        var shown = details.Where(d => !string.IsNullOrEmpty(d)).ToArray();
        if (shown.Length > 0)
        {
            spans.Add(new CellSpan(string.Join(", ", shown), CellTone.Muted));
        }

        return new ValueLine(spans);
    }

    /// <summary>Строка исходной дорожки файла: кодек с цветом по типу и детали (разрешение/fps или частота/каналы).</summary>
    private static ValueLine TrackLine(MediaStreamInfoResponse stream)
    {
        return stream switch
        {
            VideoStreamInfoResponse v => TrackLine(CellTone.Video, v.Codec.ToString(),
                FormatHelpers.FormatResolution(v.Width, v.Height), FormatHelpers.FormatFrameRate(v.Fps)),
            AudioStreamInfoResponse a => TrackLine(CellTone.Audio, a.Codec.ToString(),
                FormatHelpers.FormatSampleRate(a.SampleRate), FormatHelpers.FormatChannels(a.Channels)),
            _ => new ValueLine([new CellSpan(stream.Codec.ToString(), CellTone.Muted)])
        };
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
