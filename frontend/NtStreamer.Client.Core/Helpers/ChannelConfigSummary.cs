using NtStreamer.Client.Core.Models.Channels;
using NtStreamer.SDK.Models;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Client.Core.Helpers;

/// <summary>
/// Единый сборщик таблицы источника: из <see cref="SourceConfig"/> - готовые <see cref="SourceRow"/>.
/// Им пользуется и карточка канала, и шаг просмотра мастера, поэтому «созданный канал» и
/// «создаваемый канал» выглядят одинаково до последней подписи.
/// <para>
/// Файл подписывается снимком из ответа хранилища: конфиг хранит только
/// <see cref="FileSourceConfig.StorageFileId"/>, а имени, дорожек и битрейта в нём нет. Прямых путей
/// к файлам на диске сервера в контракте нет - канал, заведённый прежним способом, приходит без
/// идентификатора и так же подписывается.
/// </para>
/// </summary>
public static class ChannelConfigSummary
{
    /// <summary>
    /// Строки таблицы источника.
    /// </summary>
    /// <param name="source">Конфиг источника; null - неизвестный канал.</param>
    /// <param name="storageFile">Снимок файла из хранилища; null - файл неизвестен или удалён.</param>
    /// <param name="bitrate">Средний битрейт по метрикам; null - строку не показывать (при создании метрик ещё нет).</param>
    public static IReadOnlyList<SourceRow> Build(SourceConfig? source, UploadFileResponse? storageFile = null,
        string? bitrate = null)
    {
        var rows = new List<SourceRow>(4)
        {
            SourceRow.Text("Тип источника", SourceConfigDisplay.GetSourceTypeLabel(source)),
            BuildSourceRow(source, storageFile)
        };

        if (bitrate is not null)
        {
            rows.Add(SourceRow.Text("Битрейт", bitrate));
        }

        rows.Add(BuildTranscodingRow((source as FileSourceConfig)?.Transcoding));
        return rows;
    }

    /// <summary>То же для черновика мастера: конфиг собирается из черновика, файл берётся из него же.</summary>
    /// <exception cref="InvalidOperationException">Источник в черновике ещё не выбран.</exception>
    public static IReadOnlyList<SourceRow> Build(ChannelDraft draft, string? bitrate = null)
    {
        return Build(draft.BuildSourceConfig(), draft.FileSnapshot, bitrate);
    }

    private static SourceRow BuildSourceRow(SourceConfig? source, UploadFileResponse? storageFile)
    {
        return source switch
        {
            FileSourceConfig file => BuildFileRow(file, storageFile),
            GeneratorSourceConfig generator => new SourceRow("Источник", BuildGeneratorLines(generator)),
            _ => new SourceRow("Источник", [new ValueLine([new CellSpan("-", CellTone.Muted)])])
        };
    }

    private static SourceRow BuildFileRow(FileSourceConfig source, UploadFileResponse? file)
    {
        if (file is not null)
        {
            return new SourceRow("Источник", BuildFileLines(file));
        }

        // Без идентификатора файл описать нечем: это канал прежнего способа, с путём на диске сервера.
        string label = source.StorageFileId is null ? "не из медиахранилища" : "файл не найден в хранилище";
        return new SourceRow("Источник", [TitleLine(label)]);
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

    /// <summary>Строка одной дорожки: цветной кодек (видео/аудио) и приглушённые детали.</summary>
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
}
