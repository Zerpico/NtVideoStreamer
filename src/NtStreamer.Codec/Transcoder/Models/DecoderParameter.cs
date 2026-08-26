using FFmpeg.AutoGen;

namespace NtStreamer.Codec.Transcoder.Models;

/// <summary>
/// Parameters used to open a video decoder. <paramref name="DeviceType"/> is chosen by the
/// <see cref="Hardware.HardwareAccelerationSelector"/>; NONE means software decoding.
/// </summary>
public sealed record DecoderParameter(
    FrameParameter FrameParameter,
    AVCodecID CodecId,
    AVHWDeviceType DeviceType = AVHWDeviceType.AV_HWDEVICE_TYPE_NONE);
