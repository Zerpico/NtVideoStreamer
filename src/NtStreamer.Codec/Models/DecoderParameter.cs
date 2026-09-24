using FFmpeg.AutoGen;

namespace NtStreamer.Codec.Models;

/// <summary>
/// Параметры открытия видео-декодера. DeviceType выбирает HardwareAccelerationSelector;
/// NONE = software
/// </summary>
public sealed record DecoderParameter(
    FrameParameter FrameParameter,
    AVCodecID CodecId,
    AVHWDeviceType DeviceType = AVHWDeviceType.AV_HWDEVICE_TYPE_NONE);

/// <summary>
/// Параметры открытия аудио-декодера. AudioParameter описывает sample rate и число каналов;
/// Format обычно AV_SAMPLE_FMT_NONE - декодер сам определит формат из потока. Extradata -
/// опциональные setup-данные (напр. AAC AudioSpecificConfig)
/// </summary>
public sealed record AudioDecoderParameter(
    AVCodecID CodecId,
    AudioParameter AudioParameter,
    byte[]? Extradata = null);
