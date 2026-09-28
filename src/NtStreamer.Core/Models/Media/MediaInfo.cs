namespace NtStreamer.Core.Models;

public class MediaFileInfo
{
    public string FileName { get; init; } = string.Empty;
    public string Format { get; init; } = string.Empty;
    public string Bitrate { get; init; } = string.Empty;
    public TimeSpan Duration { get; init; }
    public IReadOnlyList<MediaStreamInfo> Streams { get; init; } = [];

    /// <summary>JPEG-превью первого кадра; null, если видео нет или извлечь не удалось</summary>
    public byte[]? Thumbnail { get; init; }
}

public class MediaStreamInfo
{
    public long BitRate { get; init; }
    public string Codec { get; init; } = string.Empty;
    public TimeSpan Duration { get; init; }
}

public class VideoStreamInfo : MediaStreamInfo
{
    public double Fps { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
}

public class AudioStreamInfo : MediaStreamInfo
{
    public int SampleRate { get; init; }
    public int Channels { get; init; }
}