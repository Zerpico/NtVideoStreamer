using System.Drawing;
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

        rows.Add(BuildTranscodingRow((source as FileSourceConfig)?.Transcoding, storageFile));
        return rows;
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
        var label = source.StorageFileId is null ? "не из медиахранилища" : "файл не найден в хранилище";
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

    private static SourceRow BuildTranscodingRow(TranscodingConfig? transcoding, UploadFileResponse? storageFile)
    {
        if (transcoding?.Video is null && transcoding?.Audio is null)
        {
            return new SourceRow("Перекодирование", [new ValueLine([new CellSpan("нет", CellTone.Muted)])]);
        }

        var lines = new List<ValueLine>();
        if (transcoding.Video is { } video)
        {
            var details = new List<string>();
            var size = DescribeSize(video, VideoSizePreview.SourceSize(storageFile));
            if (size is not null)
            {
                details.Add(size);
            }

            var rate = DescribeRate(video);
            if (rate is not null)
            {
                details.Add(rate);
            }

            lines.Add(TrackLine(CellTone.Video, SourceConfigDisplay.GetCodecLabel(video.Codec), [.. details]));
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

            lines.Add(TrackLine(CellTone.Audio, SourceConfigDisplay.GetCodecLabel(audio.Codec), [.. details]));
        }

        if (transcoding.Filters is { Count: > 0 } filters)
        {
            lines.Add(new ValueLine([new CellSpan($"+{filters.Count} фильтр(а)", CellTone.Muted)]));
        }

        return new SourceRow("Перекодирование", lines);
    }

    /// <summary>
    /// Размер так, как его понимает сервер: намерение и то, во что оно сложится. Источник бывает
    /// неизвестен (файл удалён, канал чужой) - тогда остаётся одно намерение.
    /// </summary>
    private static string? DescribeSize(VideoTranscodeConfig video, Size? source)
    {
        SizeUnit w = TranscodeCatalog.Unit(video.Width);
        SizeUnit h = TranscodeCatalog.Unit(video.Height);
        if (w == SizeUnit.Source && h == SizeUnit.Source)
        {
            return null; // размер с источника - говорить не о чем
        }

        var intent = $"{Side(video.Width, w)}×{Side(video.Height, h)}";
        if (w == SizeUnit.Pixels && h == SizeUnit.Pixels)
        {
            return intent; // пиксели есть пиксели
        }

        Size? target = source is { } src
            ? VideoSizePreview.Resolve(src.Width, src.Height, video.Width, video.Height)
            : null;
        return target is { } dst ? $"{intent} ≈{dst.Width}×{dst.Height}" : intent;
    }

    /// <summary>Одна сторона кадра в той мере, в какой её записали; разделитель тот же, что у
    /// <see cref="FormatHelpers.FormatResolution"/>, поэтому пара сторон собирается склейкой.</summary>
    private static string Side(double? value, SizeUnit unit)
    {
        return unit switch
        {
            SizeUnit.Scale => $"{TranscodeCatalog.ToPercent(value!.Value)}%",
            SizeUnit.Pixels => $"{(int)Math.Round(value!.Value)}",
            SizeUnit.Ratio => "авто",
            _ => "источник"
        };
    }

    /// <summary>Скорость потока так, как её прочитает кодировщик - прямо по трём числам контракта, не
    /// заводя режимов. Наш шаг шлёт лишь качество, средний битрейт или ничего, но описать нужно и чужой
    /// канал (потолок выше среднего - его создают другие клиенты и конфиг сервера).</summary>
    private static string? DescribeRate(VideoTranscodeConfig video)
    {
        // Качество исключает оба битрейта - так же их читает EncoderFactory и валидатор сервера.
        if (video.Quality is { } quality)
        {
            return $"VBR ({quality})";
        }

        // Потолок без среднего кодировщик игнорирует (гейт average > 0): скорость он не задаёт.
        if (video.Bitrate is not > 0)
        {
            return null;
        }

        string average = FormatHelpers.FormatBitrate(video.Bitrate.Value);

        // Потолок равен среднему (или ниже - его поднимут до среднего) - поток постоянный; выше - переменный.
        if (video.MaxBitrate is { } max and > 0)
        {
            return max <= video.Bitrate
                ? $"постоянно {average}"
                : $"переменно до {FormatHelpers.FormatBitrate(max)}, среднее {average}";
        }

        return average;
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
