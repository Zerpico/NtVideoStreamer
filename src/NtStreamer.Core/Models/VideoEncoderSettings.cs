using NtStreamer.Core.Models;

namespace NtStreamer.Core.Models;

public class VideoEncoderSettings
{
    public VideoEncoderSettings(int width, int height, int framerate = 30, CodecType codecType = CodecType.NONE)
    {
        VideoWidth = width; VideoHeight = height; Framerate = framerate; CodecType = codecType;
        CodecName = string.Empty; CodecOptions = new Dictionary<string, string>();
    }

    public int Bitrate { get; set; } = 5_000_000;
    public int KeyframeRate { get; set; } = 12;
    public int VideoWidth { get; set; }
    public int VideoHeight { get; set; }
    public FramePixelFormat VideoFormat { get; set; } = FramePixelFormat.YUV420P;
    public int Framerate { get; set; }
    public int? CRF { get; set; }
    public int? QP { get; set; }
    public EncoderPreset EncoderPreset { get; set; }
    public Dictionary<string, string> CodecOptions { get; set; }
    public CodecType CodecType { get; set; }
    public string CodecName { get; set; }
}

public enum EncoderPreset
{
    UltraFast = 0, SuperFast = 1, VeryFast = 2, Faster = 3, Fast = 4,
    Medium = 5, Slow = 6, Slower = 7, VerySlow = 8,
}
