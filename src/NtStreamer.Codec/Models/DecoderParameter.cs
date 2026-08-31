using FFmpeg.AutoGen;

namespace NtStreamer.Codec.Models;

/// <summary>
/// Parameters used to open a video decoder. <paramref name="DeviceType"/> is chosen by the
/// <see cref="Hardware.HardwareAccelerationSelector"/>; NONE means software decoding.
/// </summary>
public sealed record DecoderParameter(
    FrameParameter FrameParameter,
    AVCodecID CodecId,
    AVHWDeviceType DeviceType = AVHWDeviceType.AV_HWDEVICE_TYPE_NONE);

/// <summary>
/// Parameters used to open an audio decoder. <paramref name="AudioParameter"/> describes the stream's sample rate
/// and channel count; <see cref="AudioParameter.Format"/> is typically <see cref="AVSampleFormat.AV_SAMPLE_FMT_NONE"/>
/// so the decoder determines the format from the stream itself. <paramref name="Extradata"/> is optional codec setup
/// data (e.g. the AAC AudioSpecificConfig).
/// </summary>
public sealed record AudioDecoderParameter(
    AVCodecID CodecId,
    AudioParameter AudioParameter,
    byte[]? Extradata = null);
