using FFmpeg.AutoGen;

namespace NtStreamer.Codec.Transcoder.Models;

/// <summary>
/// Parameters used to open a video encoder. <paramref name="DeviceType"/> is chosen by the
/// <see cref="Hardware.HardwareAccelerationSelector"/>; NONE means software encoding.
/// </summary>
public sealed record EncoderParameter(
    FrameParameter FrameParameter,
    AVCodecID CodecId,
    double Fps,
    AVHWDeviceType DeviceType = AVHWDeviceType.AV_HWDEVICE_TYPE_NONE,
    int? Bitrate = null);
