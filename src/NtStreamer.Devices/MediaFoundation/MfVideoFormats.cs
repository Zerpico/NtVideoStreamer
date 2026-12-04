using NtStreamer.Core.Abstractions.Devices;
using NtStreamer.Core.Models.Devices;
using NtStreamer.Core.Models;

namespace NtStreamer.Devices.MediaFoundation;

/// <summary>
/// Подтипы видео Media Foundation -> общий <see cref="VideoFormat"/>. Незнакомый подтип - null, режим не поддерживаем.
/// </summary>
internal static class MfVideoFormats
{
    // Media Foundation кодирует RGB-подтипы не FOURCC, а кодами D3DFORMAT; байты в памяти идут как B, G, R.
    private static readonly Dictionary<uint, VideoFormat> D3DFormats = new()
    {
        [20] = VideoFormat.Raw(FramePixelFormat.BGR24),
        [21] = VideoFormat.Raw(FramePixelFormat.BGRA),
        [22] = VideoFormat.Raw(FramePixelFormat.BGR0),
        [23] = VideoFormat.Raw(FramePixelFormat.RGB565LE),
        [24] = VideoFormat.Raw(FramePixelFormat.RGB555LE),
        [50] = VideoFormat.Raw(FramePixelFormat.GRAY8),
        [81] = VideoFormat.Raw(FramePixelFormat.GRAY16LE),
    };

    private static readonly Dictionary<string, VideoFormat> FourCcFormats = new(StringComparer.Ordinal)
    {
        ["NV12"] = VideoFormat.Raw(FramePixelFormat.NV12),
        ["NV21"] = VideoFormat.Raw(FramePixelFormat.NV21),
        ["YUY2"] = VideoFormat.Raw(FramePixelFormat.YUYV422),
        ["YUYV"] = VideoFormat.Raw(FramePixelFormat.YUYV422),
        ["UYVY"] = VideoFormat.Raw(FramePixelFormat.UYVY422),
        ["YVYU"] = VideoFormat.Raw(FramePixelFormat.YVYU422),
        ["I420"] = VideoFormat.Raw(FramePixelFormat.YUV420P),
        ["IYUV"] = VideoFormat.Raw(FramePixelFormat.YUV420P),
        ["P010"] = VideoFormat.Raw(FramePixelFormat.P010LE),
        ["Y800"] = VideoFormat.Raw(FramePixelFormat.GRAY8),
        ["MJPG"] = VideoFormat.Compressed(CodecType.MJPEG),
        ["H264"] = VideoFormat.Compressed(CodecType.H264),
        ["AVC1"] = VideoFormat.Compressed(CodecType.H264),
        ["HEVC"] = VideoFormat.Compressed(CodecType.HEVC),
        ["H265"] = VideoFormat.Compressed(CodecType.HEVC),
        ["HVC1"] = VideoFormat.Compressed(CodecType.HEVC),
    };

    public static VideoFormat? FromSubtype(Guid subtype)
    {
        uint code = FourCc(subtype);
        if (D3DFormats.TryGetValue(code, out var d3d))
        {
            return d3d;
        }

        Span<char> chars = stackalloc char[4];
        for (int i = 0; i < 4; i++)
        {
            byte b = (byte)(code >> (8 * i));
            if (b < 0x20 || b > 0x7E)
            {
                return null;
            }

            chars[i] = char.ToUpperInvariant((char)b);
        }

        return FourCcFormats.TryGetValue(new string(chars), out var format) ? format : null;
    }

    // Подтипы MF строятся как {FOURCC-0000-0010-8000-00AA00389B71}: код лежит в первых четырёх байтах.
    private static uint FourCc(Guid subtype)
    {
        Span<byte> bytes = stackalloc byte[16];
        subtype.TryWriteBytes(bytes);
        return BitConverter.ToUInt32(bytes);
    }
}
