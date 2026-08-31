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
}

public sealed class GeneratorSourceConfig : SourceConfig
{
    public int Width { get; set; } = 640;
    public int Height { get; set; } = 480;
    public int Fps { get; set; } = 25;
    public FrameGeneratorType Pattern { get; set; } = FrameGeneratorType.Box;
    
    public string? VideoCodec { get; set; }
}

public enum FrameGeneratorType
{
    Box = 0,
    TvTest = 1,
    MovingBall = 2,
    Checkerboard = 3,
    ScrollingBars = 4
}
