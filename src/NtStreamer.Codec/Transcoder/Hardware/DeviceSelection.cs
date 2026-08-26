using FFmpeg.AutoGen;

namespace NtStreamer.Codec.Transcoder.Hardware;

/// <summary>
/// The outcome of hardware acceleration selection for one transcoding chain.
/// <para>
/// The selector keeps decode+filter+encode on the same device whenever possible (zero cross-device copies).
/// When a device can only decode (e.g. an NVIDIA GPU that decodes but cannot encode the target codec), the
/// selection becomes hybrid: decoding stays on hardware while encoding falls back to software. That is still
/// faster than a full software path because decoding and filtering remain accelerated.
/// </para>
/// </summary>
public sealed record DeviceSelection(
    AVHWDeviceType DecodeDevice,
    AVHWDeviceType EncodeDevice,
    AVHWDeviceType FilterDevice,
    bool IsHybrid)
{
    /// <summary> Software-only selection (no hardware acceleration). </summary>
    public static DeviceSelection Software { get; } = new(
        AVHWDeviceType.AV_HWDEVICE_TYPE_NONE,
        AVHWDeviceType.AV_HWDEVICE_TYPE_NONE,
        AVHWDeviceType.AV_HWDEVICE_TYPE_NONE,
        IsHybrid: false);

    /// <summary> True when the entire chain runs on the same hardware device. </summary>
    public bool IsFullyHardware =>
        !IsHybrid && DecodeDevice != AVHWDeviceType.AV_HWDEVICE_TYPE_NONE && DecodeDevice == EncodeDevice;

    /// <summary> True when decode and encode run on different devices (a copy through system memory is required). </summary>
    public bool RequiresCrossDeviceTransfer => DecodeDevice != EncodeDevice;
}
