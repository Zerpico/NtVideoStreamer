using NtStreamer.SDK.Models;

namespace NtStreamer.Frontend.Shared.Models;

public abstract class ChannelFormModel
{
    public string Path { get; set; } = "";
    public bool Enabled { get; set; } = true;
}

public sealed class FileChannelFormModel : ChannelFormModel
{
    public Guid? StorageFileId { get; set; }
    public bool FileLoop { get; set; }
    public TranscodingFormModel? Transcoding { get; set; }
}

public sealed class GeneratorChannelFormModel : ChannelFormModel
{
    public int? Width { get; set; }
    public int? Height { get; set; }
    public int? Fps { get; set; }
    public FrameGeneratorType Pattern { get; set; } = FrameGeneratorType.Box;
    public string VideoCodec { get; set; } = "H264";
}

public sealed class TranscodingFormModel
{
    public VideoTranscodeFormModel? Video { get; set; }
    public AudioTranscodeFormModel? Audio { get; set; }
}

public sealed class VideoTranscodeFormModel
{
    public string Codec { get; set; } = "H264";
    public int? Width { get; set; }
    public int? Height { get; set; }
    public int? Bitrate { get; set; }
}

public sealed class AudioTranscodeFormModel
{
    public string Codec { get; set; } = "AAC";
    public int SampleRate { get; set; } = 48000;
    public int Channels { get; set; } = 2;
    public int? Bitrate { get; set; }
}
