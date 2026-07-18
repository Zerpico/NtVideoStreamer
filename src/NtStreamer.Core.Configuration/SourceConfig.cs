using System.Text.Json.Serialization;

namespace NtStreamer.Core.Configuration;

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(FileSourceConfig), typeDiscriminator: "file")]
[JsonDerivedType(typeof(GeneratorSourceConfig), typeDiscriminator: "generator")]
public abstract class SourceConfig
{
    public required string Path { get; init; }
    public bool Enabled { get; init; } = true;
}

public class FileSourceConfig : SourceConfig
{
    public string FilePath { get; set; }
    public bool Loop { get; set; } = true;

    public FileSourceConfig()
    {

    }
}

public class GeneratorSourceConfig : SourceConfig
{
    public int Width { get; set; } = 640;
    public int Height { get; set; } = 480;
    public int Fps { get; set; } = 25;
    public GeneratorSourceConfig()
    {

    }
}
