using FFmpeg.AutoGen;

namespace NtStreamer.Codec.Models;

/// <summary>
/// Параметры открытия видео-энкодера. DeviceType выбирает HardwareAccelerationSelector;
/// NONE = software. PreferredSoftwarePixelFormat - формат, который отдаёт software-декодер
/// (обычно sw_format hw-пула, напр. NV12). Software-энкодер откроется на нём, если он его
/// поддерживает, - так hybrid download избегает лишнего sws_scale; иначе фабрика оставит
/// формат FrameParameter. Для hw-энкодеров игнорируется (они используют формат устройства)
/// </summary>
public sealed record EncoderParameter(
    FrameParameter FrameParameter,
    AVCodecID CodecId,
    double Fps,
    AVHWDeviceType DeviceType = AVHWDeviceType.AV_HWDEVICE_TYPE_NONE,
    int? Bitrate = null);

/// <summary>
/// Параметры открытия аудио-энкодера - аудио-аналог EncoderParameter. AudioParameter
/// описывает желаемые sample rate, число каналов и формат; если энкодер его не поддерживает,
/// фабрика подберёт поддерживаемый
/// </summary>
public sealed record AudioEncoderParameter(
    AVCodecID Codec,
    AudioParameter AudioParameter,
    int? Bitrate = null);
