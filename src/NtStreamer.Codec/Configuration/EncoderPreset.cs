using System.ComponentModel;

namespace NtStreamer.Codec.Configuration;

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