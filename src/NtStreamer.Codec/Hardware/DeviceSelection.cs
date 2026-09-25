using FFmpeg.AutoGen;

namespace NtStreamer.Codec.Hardware;

/// <summary>
/// Результат выбора hwaccel для одной транскод-цепочки. Селектор старается держать
/// decode+filter+encode на одном устройстве (без копий между устройствами). Когда устройство
/// умеет только decode (напр. NVIDIA GPU без encode нужного кодека), выбор hybrid: decode на
/// железе, encode в software. Это всё равно быстрее полного software, т.к. decode и filter
/// остаются ускоренными.
/// </summary>
internal sealed record DeviceSelection(
    AVHWDeviceType DecodeDevice,
    AVHWDeviceType EncodeDevice,
    AVHWDeviceType FilterDevice,
    bool IsHybrid)
{
    // Software-only выбор (без hwaccel).
    public static DeviceSelection Software { get; } = new(
        AVHWDeviceType.AV_HWDEVICE_TYPE_NONE,
        AVHWDeviceType.AV_HWDEVICE_TYPE_NONE,
        AVHWDeviceType.AV_HWDEVICE_TYPE_NONE,
        IsHybrid: false);

    /// <summary> True, когда вся цепочка работает на одном устройстве </summary>
    public bool IsFullyHardware =>
        !IsHybrid && DecodeDevice != AVHWDeviceType.AV_HWDEVICE_TYPE_NONE && DecodeDevice == EncodeDevice;

    /// <summary> rue, когда decode и encode на разных устройствах (нужна копия через system memory) </summary>
    public bool RequiresCrossDeviceTransfer => DecodeDevice != EncodeDevice;
}
