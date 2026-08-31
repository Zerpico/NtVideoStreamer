using System.Text.Json.Serialization;
using NtStreamer.Core.Models;

namespace NtStreamer.Core.Configuration;

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(FileSourceConfig), typeDiscriminator: "file")]
[JsonDerivedType(typeof(GeneratorSourceConfig), typeDiscriminator: "generator")]
public abstract class SourceConfig
{
    public required string Path { get; set; }
    public bool Enabled { get; set; } = true;

    public static string NormalizePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return string.Empty;
        return path.Trim().Trim('/').Trim('\\');
    }

    public abstract SourceConfig Clone();
}

public class FileSourceConfig : SourceConfig
{
    public string FilePath { get; set; } = string.Empty;
    public Guid? StorageFileId { get; set; }
    public bool Loop { get; set; } = true;

    public FileSourceConfig()
    {
    }

    public override SourceConfig Clone() => new FileSourceConfig
    {
        Path = Path,
        Enabled = Enabled,
        FilePath = FilePath,
        StorageFileId = StorageFileId,
        Loop = Loop
    };
}

public class GeneratorSourceConfig : SourceConfig
{
    public int Width { get; set; } = 640;
    public int Height { get; set; } = 480;
    public int Fps { get; set; } = 25;
    public FrameGeneratorType Pattern { get; set; } = FrameGeneratorType.Box;
    
    public CodecType? VideoCodec { get; set; }

    public GeneratorSourceConfig()
    {
    }

    public override SourceConfig Clone() => new GeneratorSourceConfig
    {
        Path = Path,
        Enabled = Enabled,
        Width = Width,
        Height = Height,
        Fps = Fps,
        Pattern = Pattern,
        VideoCodec = VideoCodec
    };
}

/// <summary> Тип тестового паттерна кадра, генерируемого источником. </summary>
public enum FrameGeneratorType
{
    Box = 0,
    TvTest = 1,
    MovingBall = 2,
    ScrollingBars = 3,
    Checkerboard = 4
}
