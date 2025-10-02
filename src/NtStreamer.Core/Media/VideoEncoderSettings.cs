using System.ComponentModel;
using NtStreamer.Core.Media.Video;

namespace NtStreamer.Core.Media;

/// <summary> Represents a video encoder configuration. </summary>
public class VideoEncoderSettings
{
    /// <summary> Initializes a new instance of the <see cref="VideoEncoderSettings"/> class with default video settings values. </summary>
    /// <param name="width">The video frame width.</param>
    /// <param name="height">The video frame height.</param>
    /// <param name="framerate">The video frames per seconds (fps) value.</param>
    /// <param name="codecType">The video encoder.</param>
    public VideoEncoderSettings(int width, int height, int framerate = 30, CodecType codecType = CodecType.NONE)
    {
        VideoWidth = width;
        VideoHeight = height;
        Framerate = framerate;
        CodecType = codecType;
        CodecName = string.Empty;
        CodecOptions = new Dictionary<string, string>();
    }

    /// <summary>
    /// Gets or sets the video stream bitrate (bytes per second). The default value is 5,000,000 B/s.
    /// If CRF (for H.264/H.265) is set, this value will be ignored.
    /// </summary>
    public int Bitrate { get; set; } = 5_000_000;

    /// <summary>  Gets or sets the GoP value. The default value is 12. </summary>
    public int KeyframeRate { get; set; } = 12;

    /// <summary> Gets or sets the video frame width. </summary>
    public int VideoWidth { get; set; }

    /// <summary> Gets or sets the video frame height. </summary>
    public int VideoHeight { get; set; }

    /// <summary> Gets or sets the output video pixel format. The default value is YUV420p. </summary>
    public FramePixelFormat VideoFormat { get; set; } = FramePixelFormat.YUV420P;

    /// <summary> Gets or sets video frame rate (FPS) value. The default value is 30 frames/s. </summary>
    public int Framerate { get; set; }

    /// <summary> Gets or sets the Constant Rate Factor. It supports only H.264 and H.265 codecs. </summary>
    public int? CRF { get; set; }

    /// <summary> Gets or sets the Quantization Parameter. It supports only the H.266 codec. </summary>
    public int? QP { get; set; }

    /// <summary> Gets or sets the encoder preset. It supports only H.264, H.265, and H.266 codecs. </summary>
    public EncoderPreset EncoderPreset { get; set; }

    /// <summary> Gets or sets the dictionary with custom codec options. </summary>
    public Dictionary<string, string> CodecOptions { get; set; }

    /// <summary> Gets or sets the codec for this stream. </summary>
    public CodecType CodecType { get; set; }

    /// <summary> Gets or sets the encoder name. Overwrites <see cref="CodecType"/> property.</summary>
    public string CodecName { get; set; }
}

/// <summary>
/// The presets for H264, H265 (HEVC), and H266 (VVC) video encoders.
/// <para>Fast presets = faster encoding, worse compression.</para>
/// <para>Slow presets = longer encoding, better compression.</para>
/// </summary>
public enum EncoderPreset
{
    [Description("ultrafast")]
    UltraFast = 0,

    [Description("superfast")]
    SuperFast = 1,

    [Description("veryfast")]
    VeryFast = 2,

    [Description("faster")]
    Faster = 3,

    [Description("fast")]
    Fast = 4,

    [Description("medium")]
    Medium = 5,

    [Description("slow")]
    Slow = 6,

    [Description("slower")]
    Slower = 7,

    [Description("veryslow")]
    VerySlow = 8,
}