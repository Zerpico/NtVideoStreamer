using System.Text.Json.Serialization;

namespace NtStreamer.SDK.Models;

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(FileSourceConfig), typeDiscriminator: "file")]
[JsonDerivedType(typeof(GeneratorSourceConfig), typeDiscriminator: "generator")]
public abstract class SourceConfig
{
    public required string Path { get; set; }
    public bool Enabled { get; set; } = true;
}

public sealed class FileSourceConfig : SourceConfig
{
    public string FilePath { get; set; } = "";
    public Guid? StorageFileId { get; set; }
    public bool Loop { get; set; } = true;
    public TranscodingConfig? Transcoding { get; set; }
}

public sealed class GeneratorSourceConfig : SourceConfig
{
    public int Width { get; set; } = 640;
    public int Height { get; set; } = 480;
    public int Fps { get; set; } = 25;
    public FrameGeneratorType Pattern { get; set; } = FrameGeneratorType.Box;

    public CodecType? VideoCodec { get; set; }
}

public enum FrameGeneratorType
{
    Box = 0,
    TvTest = 1,
    MovingBall = 2,
    Checkerboard = 3,
    ScrollingBars = 4
}

public class TranscodingConfig
{
    public VideoTranscodeConfig? Video { get; set; }
    public AudioTranscodeConfig? Audio { get; set; }
    public List<FilterConfig>? Filters { get; set; } = [];

    public TranscodingConfig Clone() => new()
    {
        Video = Video?.Clone(),
        Audio = Audio?.Clone(),
        Filters = Filters == null ? null : [.. Filters.Select(f => f.Clone())]
    };
}

public class VideoTranscodeConfig
{
    public CodecType Codec { get; set; } = CodecType.H264;
    public int? Width { get; set; }
    public int? Height { get; set; }
    public int? Bitrate { get; set; }

    public VideoTranscodeConfig Clone() => new()
    {
        Codec = Codec,
        Width = Width,
        Height = Height,
        Bitrate = Bitrate
    };
}

public class AudioTranscodeConfig
{
    public CodecType Codec { get; set; } = CodecType.AAC;
    public int SampleRate { get; set; } = 48000;
    public int Channels { get; set; } = 2;
    public int? Bitrate { get; set; }

    public AudioTranscodeConfig Clone() => new()
    {
        Codec = Codec,
        SampleRate = SampleRate,
        Channels = Channels,
        Bitrate = Bitrate
    };
}

public class FilterConfig
{
    public FilterConfig Clone() => new();
}
