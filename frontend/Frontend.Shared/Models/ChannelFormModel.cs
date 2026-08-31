using NtStreamer.SDK.Models;

namespace NtStreamer.Frontend.Shared.Models;

public sealed class ChannelFormModel
{
    public string SourceType { get; set; } = "file";
    public string Path { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public Guid? StorageFileId { get; set; }
    public bool FileLoop { get; set; }
    public int? Width { get; set; }
    public int? Height { get; set; }
    public int? Fps { get; set; }
    public FrameGeneratorType Pattern { get; set; } = FrameGeneratorType.Box;
    public string VideoCodec { get; set; } = "H264";
}
