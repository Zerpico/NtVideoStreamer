using NtStreamer.SDK.Models.Responses;
using NtStreamer.SDK.Models;

namespace NtStreamer.Client.Shared.Formatting;

public sealed record ProcessingInfo(string Stage, string Details);

public static class ChannelText
{
    public static string Pattern(FrameGeneratorType pattern) => pattern switch
    {
        FrameGeneratorType.Box => "Прямоугольник",
        FrameGeneratorType.TvTest => "ТВ-полосы",
        FrameGeneratorType.MovingBall => "Движущийся мяч",
        FrameGeneratorType.Checkerboard => "Шахматная доска",
        FrameGeneratorType.ScrollingBars => "Движущиеся полосы",
        _ => pattern.ToString()
    };

    public static IReadOnlyList<TrackInfoResponse> SourceTracks(UploadFileResponse file) =>
        (file.MediaInfo?.Streams ?? []).Select(stream => stream switch
        {
            VideoStreamInfoResponse video => (TrackInfoResponse)new VideoTrackInfoResponse { CodecType = video.Codec, Width = video.Width, Height = video.Height, FrameRate = video.Fps },
            AudioStreamInfoResponse audio => new AudioTrackInfoResponse { CodecType = audio.Codec, SampleRate = audio.SampleRate, Channels = audio.Channels },
            _ => new GenericTrackInfoResponse { CodecType = stream.Codec }
        }).ToArray();

    public static string Dimension(double? value) => value switch
    {
        null or 0 => "исходная",
        -1 => "по пропорциям",
        > 0 and < 1 => $"{value * 100:0.##}%",
        _ => $"{value:0.##} px"
    };

    public static IReadOnlyList<ProcessingInfo> Transcoding(SourceConfig? source, UploadFileResponse? file)
    {
        if (source is not FileSourceConfig fileSource)
            return [];
        if (fileSource.Transcoding is not { } config)
            return [];
        if (config.Video is null && config.Audio is null && config.Filters is not { Count: > 0 })
            return [];
        var lines = new List<ProcessingInfo>();
        string Input(bool video) => file?.MediaInfo?.Streams.FirstOrDefault(s => video ? s is VideoStreamInfoResponse : s is AudioStreamInfoResponse)?.Codec.ToString().ToUpperInvariant() ?? "Источник";
        if (config.Video is { } v)
        {
            var parts = new List<string> { $"{Input(true)} → {v.Codec.ToString().ToUpperInvariant()}" };
            if (v.Width is not null || v.Height is not null)
                parts.Add($"{Dimension(v.Width)} × {Dimension(v.Height)}");
            if (v.Quality is { } quality) parts.Add($"качество {quality}/100");
            else
            {
                if (v.Bitrate is { } bitrate) parts.Add(Units.Bitrate(bitrate));
                if (v.MaxBitrate is { } max) parts.Add($"макс. {Units.Bitrate(max)}");
            }
            lines.Add(new("Видео", string.Join(" · ", parts)));
        }
        else lines.Add(new("Видео", "Без перекодирования"));
        if (config.Audio is { } a)
            lines.Add(new("Аудио", $"{Input(false)} → {a.Codec.ToString().ToUpperInvariant()} · {a.SampleRate / 1000d:0.##} кГц · {a.Channels} кан." + (a.Bitrate is { } b ? $" · {Units.Bitrate(b)}" : "")));
        else lines.Add(new("Аудио", "Без перекодирования"));
        if (config.Filters is { Count: > 0 } filters)
            lines.Add(new("Фильтры", $"{filters.Count} (параметры недоступны в API)"));
        return lines;
    }
    public static string State(ChannelInfoResponse channel) => !channel.Enabled ? "Отключён"
        : channel.IsActive ? "В эфире" : "Не запущен";

    public static string StateClass(ChannelInfoResponse channel) => !channel.Enabled ? "disabled"
        : channel.IsActive ? "live" : "waiting";

    public static string Track(TrackInfoResponse track) => track switch
    {
        VideoTrackInfoResponse video => $"{video.Width} × {video.Height} · {video.FrameRate:0.##} fps",
        AudioTrackInfoResponse audio => $"{audio.SampleRate / 1000d:0.##} кГц · {audio.Channels} кан.",
        _ => track.SdpCodecName
    };
}
