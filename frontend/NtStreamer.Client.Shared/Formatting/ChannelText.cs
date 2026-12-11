using NtStreamer.SDK.Models.Responses;
using NtStreamer.SDK.Models;
using NtStreamer.Client.Shared.ViewModels;

namespace NtStreamer.Client.Shared.Formatting;

public sealed record ProcessingInfo(string Stage, string Details);

public static class ChannelText
{
    public static string SourceType(ChannelSourceKind? sourceKind) => sourceKind switch
    {
        ChannelSourceKind.File => FileSourceLabel,
        ChannelSourceKind.Generator => GeneratorSourceLabel,
        ChannelSourceKind.Device => DeviceSourceLabel,
        _ => "Неизвестный тип"
    };

    public static string SourceType(SourceConfig? source) => source switch
    {
        FileSourceConfig => SourceType(ChannelSourceKind.File),
        GeneratorSourceConfig => SourceType(ChannelSourceKind.Generator),
        DeviceSourceConfig => SourceType(ChannelSourceKind.Device),
        _ => SourceType((ChannelSourceKind?)null)
    };

    private const string FileSourceLabel = "Файл";
    private const string GeneratorSourceLabel = "Генератор";
    private const string DeviceSourceLabel = "Устройство";

    public static string CodecLabel(CodecType codec) => codec switch
    {
        CodecType.H264 => "H.264",
        CodecType.HEVC => "HEVC",
        CodecType.VVC => "VVC",
        CodecType.MPEG1VIDEO => "MPEG-1 Video",
        CodecType.MPEG2VIDEO => "MPEG-2 Video",
        CodecType.MPEG4 => "MPEG-4",
        CodecType.MJPEG => "Motion JPEG",
        CodecType.VP8 => "VP8",
        CodecType.VP9 => "VP9",
        CodecType.AV1 => "AV1",
        CodecType.AAC => "AAC",
        CodecType.MP3 => "MP3",
        CodecType.MP2 => "MP2",
        CodecType.OPUS => "Opus",
        CodecType.VORBIS => "Vorbis",
        CodecType.FLAC => "FLAC",
        CodecType.AC3 => "AC-3",
        CodecType.EAC3 => "E-AC-3",
        _ => codec.ToString()
    };

    public static string TrackTypeLabel(TrackInfoResponse track, string unknown = "Трек") =>
        TrackTypeLabel(track is VideoTrackInfoResponse, track is AudioTrackInfoResponse, unknown);

    public static string TrackTypeLabel(TrackMetricsResponse track, string unknown = "Трек") =>
        TrackTypeLabel(track is VideoTrackMetricsResponse, track is AudioTrackMetricsResponse, unknown);

    public static string? MediaFormat(string? format) =>
        string.IsNullOrWhiteSpace(format) ? null : format.ToUpperInvariant();

    private static string TrackTypeLabel(bool video, bool audio, string unknown) =>
        video ? "Видео" : audio ? "Аудио" : unknown;

    /// <summary>Краткие сведения для строки файла в медиатеке и редакторе канала.</summary>
    public static string FileSummary(UploadFileResponse file, bool includeAudioTrackCount = false)
    {
        var parts = new List<string> { Units.Bytes(file.Length) };
        if (MediaFormat(file.MediaInfo?.Format) is { } format)
            parts.Add(format);
        if (file.MediaInfo is { DurationMs: > 0 } media)
            parts.Add(Units.ClockDuration(media.DurationMs));

        var video = file.MediaInfo?.Streams.OfType<VideoStreamInfoResponse>().FirstOrDefault();
        if (video is not null)
            parts.Add($"{video.Width} × {video.Height}");

        if (includeAudioTrackCount)
        {
            var audioCount = file.MediaInfo?.Streams.OfType<AudioStreamInfoResponse>().Count() ?? 0;
            if (audioCount > 0)
                parts.Add(audioCount == 1 ? "аудио" : $"{audioCount} аудио-дорожки");
        }

        return string.Join(" · ", parts);
    }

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
        string Input(bool video) => file?.MediaInfo?.Streams.FirstOrDefault(s => video ? s is VideoStreamInfoResponse : s is AudioStreamInfoResponse) is { } stream
            ? CodecLabel(stream.Codec)
            : "Источник";
        if (config.Video is { } v)
        {
            var parts = new List<string> { $"{Input(true)} → {CodecLabel(v.Codec)}" };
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
            lines.Add(new("Аудио", $"{Input(false)} → {CodecLabel(a.Codec)} · {Units.SampleRate(a.SampleRate.Hz)} · {a.Channels} кан." + (a.Bitrate is { } b ? $" · {Units.Bitrate(b)}" : "")));
        else lines.Add(new("Аудио", "Без перекодирования"));
        if (config.Filters is { Count: > 0 } filters)
            lines.Add(new("Фильтры", $"{filters.Count} (параметры недоступны в API)"));
        return lines;
    }
    public static string State(ChannelInfoResponse channel)
    {
        var status = channel.Status;
        var label = status.Phase switch
        {
            ChannelPhase.Disabled => "Отключён",
            ChannelPhase.Starting => "Запускается",
            ChannelPhase.Live => "В эфире",
            ChannelPhase.Reconnecting => "Переподключение",
            ChannelPhase.Stopped => "Остановлен",
            _ => "Неизвестное состояние"
        };
        if (status.Problem is { } problem) label += $": {problem.Message}";
        if (status.NextAttemptAt is { } at) label += $" · повтор в {at.ToLocalTime():HH:mm:ss}";
        return label;
    }

    public static string StateClass(ChannelInfoResponse channel) => channel.Status.Phase switch
    {
        ChannelPhase.Live => "live", ChannelPhase.Starting => "starting", ChannelPhase.Reconnecting => "reconnecting",
        ChannelPhase.Stopped => "stopped", ChannelPhase.Disabled => "disabled", _ => "unknown"
    };

    public static string Track(TrackInfoResponse track) => track switch
    {
        VideoTrackInfoResponse video => $"{video.Width} × {video.Height} · {video.FrameRate:0.##} fps",
        AudioTrackInfoResponse audio => $"{Units.SampleRate(audio.SampleRate)} · {audio.Channels} кан.",
        _ => track.SdpCodecName
    };
}
