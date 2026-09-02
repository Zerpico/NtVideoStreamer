using FFmpeg.AutoGen;

namespace NtStreamer.Codec.Models;

/// <summary>
/// Parameters used to open a video encoder. <paramref name="DeviceType"/> is chosen by the
/// <see cref="Hardware.HardwareAccelerationSelector"/>; NONE means software encoding.
/// <paramref name="PreferredSoftwarePixelFormat"/> is the pixel format a software decoder hands down (typically the
/// hardware pool's <c>sw_format</c>, e.g. NV12). A software encoder is opened on that format when it supports it, so
/// the hybrid download path avoids an extra <c>sws_scale</c>; otherwise the factory keeps <see cref="FrameParameter"/>'s
/// format. Ignored for hardware encoders (they use the device format).
/// </summary>
public sealed record EncoderParameter(
    FrameParameter FrameParameter,
    AVCodecID CodecId,
    double Fps,
    AVHWDeviceType DeviceType = AVHWDeviceType.AV_HWDEVICE_TYPE_NONE,
    int? Bitrate = null);

/// <summary>
/// Parameters used to open an audio encoder. The audio counterpart of <see cref="EncoderParameter"/>.
/// <paramref name="AudioParameter"/> describes the desired sample rate, channel count and sample format;
/// if the encoder does not support the requested format, the factory picks a supported one.
/// </summary>
public sealed record AudioEncoderParameter(
    AVCodecID Codec,
    AudioParameter AudioParameter,
    int? Bitrate = null);
