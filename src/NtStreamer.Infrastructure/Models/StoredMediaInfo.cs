using System.Text.Json.Serialization;
using NtStreamer.Core.Models;

namespace NtStreamer.Infrastructure.Models;

public sealed class StoredMediaInfo
{
    public string Format { get; init; } = string.Empty;
    public string Bitrate { get; init; } = string.Empty;
    public long DurationMs { get; init; }
    public IReadOnlyList<StoredMediaStreamInfo> Streams { get; init; } = [];
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(StoredMediaStreamInfo), "generic")]
[JsonDerivedType(typeof(StoredVideoStreamInfo), "video")]
[JsonDerivedType(typeof(StoredAudioStreamInfo), "audio")]
public class StoredMediaStreamInfo
{
    public long BitRate { get; init; }
    public CodecType Codec { get; init; }
    public long DurationMs { get; init; }
}

public sealed class StoredVideoStreamInfo : StoredMediaStreamInfo
{
    public double Fps { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
}

public sealed class StoredAudioStreamInfo : StoredMediaStreamInfo
{
    public int SampleRate { get; init; }
    public int Channels { get; init; }
}
