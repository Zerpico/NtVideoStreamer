namespace NtStreamer.Core.Models.Devices;

public enum CaptureDeviceType
{
    Video,
    Audio,
}

/// <summary> Подсистема ОС, через которую идёт захват </summary>
public enum CaptureBackend
{
    MediaFoundation,
    V4l2,
    Alsa,
}

/// <summary>
/// Устройство захвата так, как его видит бэкенд ОС.
/// </summary>
/// <param name="Id">Стабильный короткий идентификатор (<c>video-3f9a1c2b5e7d0a14</c>), безопасный для URL</param>
/// <param name="Name">Отображаемое имя устройства</param>
/// <param name="Type">Видео или аудио</param>
/// <param name="Backend">Бэкенд, который нашёл устройство</param>
/// <param name="SystemPath">Системный путь: symbolic link / endpoint id / <c>/dev/videoN</c></param>
public sealed record CaptureDeviceInfo(
    string Id,
    string Name,
    CaptureDeviceType Type,
    CaptureBackend Backend,
    string SystemPath);

/// <summary>
/// Устройство вместе с режимами, которые оно умеет отдавать.
/// </summary>
public sealed record CaptureDeviceDetails(
    CaptureDeviceInfo Info,
    IReadOnlyList<VideoCapability> Video,
    IReadOnlyList<AudioCapability> Audio);
