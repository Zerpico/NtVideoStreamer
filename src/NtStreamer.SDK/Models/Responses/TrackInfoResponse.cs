using System.Text.Json.Serialization;
using NtStreamer.SDK.Models.Requests;

namespace NtStreamer.SDK.Models.Responses;

[JsonPolymorphic(TypeDiscriminatorPropertyName = "trackType")]
[JsonDerivedType(typeof(VideoTrackInfoResponse), typeDiscriminator: "video")]
[JsonDerivedType(typeof(AudioTrackInfoResponse), typeDiscriminator: "audio")]
[JsonDerivedType(typeof(GenericTrackInfoResponse), typeDiscriminator: "generic")]
public abstract class TrackInfoResponse
{
    public int Index { get; set; }
    public string TrackId { get; set; } = "";
    public string CodecType { get; set; } = "";
    public string SdpCodecName { get; set; } = "";
}

public sealed class VideoTrackInfoResponse : TrackInfoResponse
{
    public int Width { get; set; }
    public int Height { get; set; }
    public double FrameRate { get; set; }
}

public sealed class AudioTrackInfoResponse : TrackInfoResponse
{
    public int SampleRate { get; set; }
    public int Channels { get; set; }
}

public sealed class GenericTrackInfoResponse : TrackInfoResponse
{
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "sourceType")]
[JsonDerivedType(typeof(FileSourceConfigInfoResponse), typeDiscriminator: "file")]
[JsonDerivedType(typeof(GeneratorSourceConfigInfoResponse), typeDiscriminator: "generator")]
public abstract class SourceConfigInfoResponse
{
}

public sealed class FileSourceConfigInfoResponse : SourceConfigInfoResponse
{
    public string FilePath { get; set; } = "";
    public bool Loop { get; set; }
}

public sealed class GeneratorSourceConfigInfoResponse : SourceConfigInfoResponse
{
    public int Width { get; set; }
    public int Height { get; set; }
    public int Fps { get; set; }
    public FrameGeneratorType Pattern { get; set; }
}
