using System.Drawing;
using NtStreamer.Client.Core.Models.Channels;
using NtStreamer.SDK.Models;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Client.Core.Helpers;

public static class ChannelSourceSummary
{
    public static ChannelSource Build(SourceConfig? source, UploadFileResponse? file = null)
    {
        return source switch
        {
            FileSourceConfig fileSource => BuildFile(fileSource, file),
            GeneratorSourceConfig generator => BuildGenerator(generator),
            _ => new ChannelSource { Title = "-" }
        };
    }

    private static ChannelSource BuildFile(FileSourceConfig source, UploadFileResponse? file)
    {
        return new ChannelSource
        {
            TypeLabel = SourceConfigDisplay.GetSourceTypeLabel(source),
            Title = file?.Filename
                    ?? (source.StorageFileId is null ? "не из медиахранилища" : "файл не найден в хранилище"),
            Bitrate = file?.MediaInfo?.Bitrate,
            Duration = file?.MediaInfo is { DurationMs: > 0 } media
                ? FormatHelpers.FormatDuration(media.DurationMs)
                : null,
            Summary = file is not null
                ? string.Join(" · ", new[]
                {
                    !string.IsNullOrWhiteSpace(file.MediaInfo?.Bitrate)
                        ? file.MediaInfo.Bitrate
                        : FormatHelpers.FormatBytes(file.Length),
                    file.MediaInfo is { DurationMs: > 0 } info
                        ? FormatHelpers.FormatDuration(info.DurationMs)
                        : null
                }.Where(value => !string.IsNullOrEmpty(value)))
                : source.StorageFileId is { } id
                    ? $"id: {id}"
                    : null,
            Streams = file?.MediaInfo?.Streams is { } streams
                ? streams.Select(TrackSummary.From).ToArray()
                : Array.Empty<TrackSummary>(),
            Video = BuildVideo(source.Transcoding?.Video, file),
            Audio = BuildAudio(source.Transcoding?.Audio),
            FilterCount = source.Transcoding?.Filters?.Count ?? 0,
            CanTranscode = true
        };
    }

    private static ChannelSource BuildGenerator(GeneratorSourceConfig generator)
    {
        var codec = generator.VideoCodec is { } value ? value.ToString() : "raw";
        var details = new[]
        {
            FormatHelpers.FormatResolution(generator.Width, generator.Height),
            FormatHelpers.FormatFrameRate(generator.Fps)
        }.Where(value => !string.IsNullOrEmpty(value));

        return new ChannelSource
        {
            TypeLabel = SourceConfigDisplay.GetSourceTypeLabel(generator),
            Title = SourceConfigDisplay.GetPatternLabel(generator.Pattern),
            Streams = [new TrackSummary(null, codec, string.Join(", ", details), MediaType.Video)]
        };
    }

    private static TrackSummary? BuildVideo(VideoTranscodeConfig? video, UploadFileResponse? file)
    {
        if (video is null)
        {
            return null;
        }

        var details = new List<string>();
        var size = DescribeSize(video, VideoSizePreview.SourceSize(file));
        if (size is not null)
        {
            details.Add(size);
        }

        var rate = DescribeRate(video);
        if (rate is not null)
        {
            details.Add(rate);
        }

        return new TrackSummary(
            null,
            SourceConfigDisplay.GetCodecLabel(video.Codec),
            string.Join(", ", details),
            MediaType.Video);
    }

    private static TrackSummary? BuildAudio(AudioTranscodeConfig? audio)
    {
        if (audio is null)
        {
            return null;
        }

        var details = new List<string>
        {
            FormatHelpers.FormatSampleRate(audio.SampleRate),
            FormatHelpers.FormatChannels(audio.Channels)
        };
        if (audio.Bitrate is > 0)
        {
            details.Add(FormatHelpers.FormatBitrate(audio.Bitrate.Value));
        }

        return new TrackSummary(
            null,
            SourceConfigDisplay.GetCodecLabel(audio.Codec),
            string.Join(", ", details),
            MediaType.Audio);
    }

    private static string? DescribeSize(VideoTranscodeConfig video, Size? source)
    {
        SizeUnit width = TranscodeCatalog.Unit(video.Width);
        SizeUnit height = TranscodeCatalog.Unit(video.Height);
        if (width == SizeUnit.Source && height == SizeUnit.Source)
        {
            return null;
        }

        var intent = $"{Side(video.Width, width)}×{Side(video.Height, height)}";
        if (width == SizeUnit.Pixels && height == SizeUnit.Pixels)
        {
            return intent;
        }

        Size? target = source is { } value
            ? VideoSizePreview.Resolve(value.Width, value.Height, video.Width, video.Height)
            : null;
        return target is { } size ? $"{intent} ≈{size.Width}×{size.Height}" : intent;
    }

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

    private static string? DescribeRate(VideoTranscodeConfig video)
    {
        if (video.Quality is { } quality)
        {
            return $"VBR ({quality})";
        }

        if (video.Bitrate is not > 0)
        {
            return null;
        }

        var average = FormatHelpers.FormatBitrate(video.Bitrate.Value);

        if (video.MaxBitrate is { } max and > 0)
        {
            return max <= video.Bitrate
                ? $"постоянно {average}"
                : $"переменно до {FormatHelpers.FormatBitrate(max)}, среднее {average}";
        }

        return average;
    }
}
