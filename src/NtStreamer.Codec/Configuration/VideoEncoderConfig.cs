using NtStreamer.Core.Media;
using NtStreamer.Core.Media.Video;

namespace NtStreamer.Codec.Configuration;

public class VideoEncoderConfig
{
    public string CodecName { get; set; }
    public CodecType CodecID { get; set; }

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
        CodecID = CodecType.H264;
        FramePixelFormat = FramePixelFormat.YUV420P;
        Fps = fps;
        GopSize = 12;
        BitRate = (long)(width * height * 30 * 0.09978f); //magic calculate bitrate
    }

    public static VideoEncoderConfig DefaultH264Config(int width = 640, int height = 480, double fps = 25.0) => new VideoEncoderConfig(width, height, fps)
    {
        Width = width,
        Height = height,
        CodecName = "libx264",
        CodecID = CodecType.H264,
        FramePixelFormat = FramePixelFormat.YUV420P,
        Fps = fps,
        GopSize = (int)(fps / 2),
        BitRate = (long)(width * height * 30 * 0.09978f), //magic calculate bitrate

        Metadata = new()
        {
            ["profile"] = "baseline",
            ["preset"] = "fast",
            ["tune"] = "zerolatency"
        }
    };

    public static VideoEncoderConfig DefaultH265Config(int width = 640, int height = 480, double fps = 25.0) => new VideoEncoderConfig(width, height, fps)
    {
        Width = width,
        Height = height,
        CodecName = "libx265",
        CodecID = CodecType.HEVC,
        FramePixelFormat = FramePixelFormat.YUV420P,
        Fps = fps,
        GopSize = (int)(fps / 2),
        BitRate = (long)(width * height * 30 * 0.09978f), //magic calculate bitrate

        Metadata = new()
        {
            ["profile"] = "main",
            ["preset"] = "fast",
            ["tune"] = "zerolatency"
        }
    };

    public static VideoEncoderConfig DefaultFFv1Config(int width = 640, int height = 480, double fps = 25.0) => new VideoEncoderConfig(width, height, fps)
    {
        Width = width,
        Height = height,
        CodecName = "ffv1",
        CodecID = CodecType.FFV1,
        FramePixelFormat = FramePixelFormat.GRAY16LE,
        Fps = fps,
        GopSize = 1,
        Metadata = new()
        {
            ["coder"] = 1,
            ["context"] = 1,
            ["g"] = 1
        }
    };

    public static VideoEncoderConfig DefaultMJpegConfig(int width = 640, int height = 480, double fps = 25.0) => new VideoEncoderConfig(width, height, fps)
    {
        Width = width,
        Height = height,
        CodecName = "mjpeg",
        CodecID = CodecType.MJPEG,
        FramePixelFormat = FramePixelFormat.YUVJ420P,
        Fps = fps,
        GopSize = (int)(fps / 2),
        BitRate = (long)(width * height * fps * 0.09978f), //magic calculate bitrate
    };

    public override string ToString()
        => $"Codec: {CodecName}/{(CodecID == CodecType.NONE ? CodecName.ToUpper() : CodecID.ToString())}, Size: {Width}x{Height}, Fps: {Fps}";
}