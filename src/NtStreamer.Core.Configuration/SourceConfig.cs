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

    /// <summary>
    /// Optional transcoding configuration. When null the file is streamed as-is (demux only);
    /// when set, packets are decoded, optionally filtered and re-encoded into the target codecs.
    /// </summary>
    public TranscodingConfig? Transcoding { get; set; }

    public FileSourceConfig()
    {
    }

    public override SourceConfig Clone() => new FileSourceConfig
    {
        Path = Path,
        Enabled = Enabled,
        FilePath = FilePath,
        StorageFileId = StorageFileId,
        Loop = Loop,
        Transcoding = Transcoding?.Clone()
    };
}

/// <summary>
/// Optional transcoding options for a <see cref="FileSourceConfig"/>. Hardware acceleration is selected
/// automatically (NVIDIA -> Intel -> software); there are no manual device switches.
/// <para>
/// The presence of the <see cref="Video"/> / <see cref="Audio"/> blocks decides whether that media type is
/// transcoded: a missing block means "pass the track through untouched".
/// </para>
/// </summary>
public class TranscodingConfig
{
    /// <summary> Video transcoding options. Null keeps the video track as-is. </summary>
    public VideoTranscodeConfig? Video { get; set; }

    /// <summary> Audio transcoding options. Null keeps the audio track as-is. </summary>
    public AudioTranscodeConfig? Audio { get; set; }

    /// <summary> Filters applied, in order, between the decoder and the encoder. </summary>
    public List<FilterConfig>? Filters { get; set; } = [];

    public TranscodingConfig Clone() => new()
    {
        Video = Video?.Clone(),
        Audio = Audio?.Clone(),
        Filters = Filters == null ? null : [.. Filters.Select(f => f.Clone())]
    };
}

/// <summary> Target video parameters for transcoding. </summary>
public class VideoTranscodeConfig
{
    /// <summary> Target video codec. Supported: H264, HEVC (h265), VVC (h266), VP8, VP9, MPEG2VIDEO, MPEG4. </summary>
    public CodecType Codec { get; set; } = CodecType.H264;

    /// <summary> Optional target width. Null keeps the source width. </summary>
    public int? Width { get; set; }

    /// <summary> Optional target height. Null keeps the source height. </summary>
    public int? Height { get; set; }

    /// <summary> Optional target video bitrate in bits per second. </summary>
    public int? Bitrate { get; set; }

    public VideoTranscodeConfig Clone() => new()
    {
        Codec = Codec,
        Width = Width,
        Height = Height,
        Bitrate = Bitrate
    };
}

/// <summary> Target audio parameters for transcoding. </summary>
public class AudioTranscodeConfig
{
    /// <summary>
    /// Target audio codec. Supported: AAC, MP3, MP2, OPUS, PCM_ALAW, PCM_MULAW, ADPCM_G722, ADPCM_G726, etc.
    /// </summary>
    public CodecType Codec { get; set; } = CodecType.AAC;

    /// <summary> Target audio sample rate. </summary>
    public int SampleRate { get; set; } = 48000;

    /// <summary> Target audio channel count. </summary>
    public int Channels { get; set; } = 2;

    /// <summary> Optional target audio bitrate in bits per second. </summary>
    public int? Bitrate { get; set; }

    public AudioTranscodeConfig Clone() => new()
    {
        Codec = Codec,
        SampleRate = SampleRate,
        Channels = Channels,
        Bitrate = Bitrate
    };
}

/// <summary>
/// Base class for a filter inserted between the decoder and the encoder. Concrete filter types (text overlay,
/// hardware scale, etc.) derive from this and are added to the JSON polymorphic hierarchy as they are implemented.
/// </summary>
//[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
public class FilterConfig
{
    public FilterConfig Clone() => new();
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
