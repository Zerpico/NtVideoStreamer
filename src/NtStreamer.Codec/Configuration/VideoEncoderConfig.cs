using NtStreamer.Core.Models;

namespace NtStreamer.Codec.Configuration;

public class VideoEncoderConfig
{
    public string CodecName { get; set; }
    public CodecType CodecId { get; set; }

    /// <summary> Resolution of Width </summary>
    public int Width { get; set; }

    /// <summary> Resolution of Height </summary>
    public int Height { get; set; }

    /// <summary> FramePixelFormat of encoded packet </summary>
    public FramePixelFormat FramePixelFormat { get; set; }

    /// <summary> Encoded Frames per second </summary>
    public double Fps { get; set; }

    /// <summary> I-Frames per x P-frames </summary>
    public int GopSize { get; set; }

    /// <summary> Bits Per Second </summary>
    public long BitRate { get; set; }

    /// <summary> Option setting for encoder </summary>
    public Dictionary<string, object> Metadata { get; set; } = new();

    public VideoEncoderConfig(int width = 640, int height = 480, double fps = 25.0)
    {
        Width = width;
        Height = height;
        CodecName = "libx264";
        CodecId = CodecType.H264;
        FramePixelFormat = FramePixelFormat.YUV420P;
        Fps = fps;
        GopSize = 12;
        BitRate = (long)(width * height * 30 * 0.09978f); //magic calculate bitrate
    }

    public static VideoEncoderConfig DefaultH264Config(int width = 640, int height = 480, double fps = 25.0)
    {
        return new VideoEncoderConfig(width, height, fps)
        {
            Width = width,
            Height = height,
            CodecName = "libx264",
            CodecId = CodecType.H264,
            FramePixelFormat = FramePixelFormat.YUV420P,
            Fps = fps,
            GopSize = (int)(fps / 2),
            BitRate = (long)(width * height * 30 * 0.09978f), //magic calculate bitrate

            Metadata = new Dictionary<string, object>
            {
                ["profile"] = "baseline", ["preset"] = "fast", ["tune"] = "zerolatency"
            }
        };
    }

    public static VideoEncoderConfig DefaultH265Config(int width = 640, int height = 480, double fps = 25.0)
    {
        return new VideoEncoderConfig(width, height, fps)
        {
            Width = width,
            Height = height,
            CodecName = "libx265",
            CodecId = CodecType.HEVC,
            FramePixelFormat = FramePixelFormat.YUV420P,
            Fps = fps,
            GopSize = (int)(fps / 2),
            BitRate = (long)(width * height * 30 * 0.09978f), //magic calculate bitrate

            Metadata = new Dictionary<string, object>
            {
                ["profile"] = "main", ["preset"] = "fast", ["tune"] = "zerolatency"
            }
        };
    }

    public static VideoEncoderConfig DefaultFFv1Config(int width = 640, int height = 480, double fps = 25.0)
    {
        return new VideoEncoderConfig(width, height, fps)
        {
            Width = width,
            Height = height,
            CodecName = "ffv1",
            CodecId = CodecType.FFV1,
            FramePixelFormat = FramePixelFormat.GRAY16LE,
            Fps = fps,
            GopSize = 1,
            Metadata = new Dictionary<string, object> { ["coder"] = 1, ["context"] = 1, ["g"] = 1 }
        };
    }

    public static VideoEncoderConfig DefaultMJpegConfig(int width = 640, int height = 480, double fps = 25.0)
    {
        return new VideoEncoderConfig(width, height, fps)
        {
            Width = width,
            Height = height,
            CodecName = "mjpeg",
            CodecId = CodecType.MJPEG,
            FramePixelFormat = FramePixelFormat.YUVJ420P,
            Fps = fps,
            GopSize = (int)(fps / 2),
            BitRate = (long)(width * height * fps * 0.09978f) //magic calculate bitrate
        };
    }

    public override string ToString()
    {
        return
            $"Codec: {CodecName}/{(CodecId == CodecType.NONE ? CodecName.ToUpper() : CodecId.ToString())}, Size: {Width}x{Height}, Fps: {Fps}";
    }
}
