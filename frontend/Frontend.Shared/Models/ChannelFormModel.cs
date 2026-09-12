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
    public int Width { get; set; } = 640;
    public int Height { get; set; } = 480;
    public int Fps { get; set; } = 25;
    public FrameGeneratorType Pattern { get; set; } = FrameGeneratorType.Box;
    public CodecType VideoCodec { get; set; } = CodecType.H264;
}

public sealed class TranscodingFormModel
{
    public VideoTranscodeFormModel? Video { get; set; } = null;
    public AudioTranscodeFormModel? Audio { get; set; } = null;
}

public sealed class VideoTranscodeFormModel
{
    public CodecType Codec { get; set; } = CodecType.H264;
    public int? Width { get; set; }
    public int? Height { get; set; }

    /// <summary>Целевой битрейт видео в кбит/с; null — авто (кодек по умолчанию).</summary>
    public int? Bitrate { get; set; }
}

public sealed class AudioTranscodeFormModel
{
    public CodecType Codec { get; set; } = CodecType.AAC;
    public int SampleRate { get; set; } = 48000;
    public int Channels { get; set; } = 2;

    /// <summary>Целевой битрейт аудио в кбит/с; null — авто (кодек по умолчанию).</summary>
    public int? Bitrate { get; set; }
}
