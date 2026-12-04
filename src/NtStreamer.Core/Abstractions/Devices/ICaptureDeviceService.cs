using NtStreamer.Core.Models.Devices;


namespace NtStreamer.Core.Abstractions.Devices;

/// <summary>
/// Устройства захвата всех бэкендов текущей платформы.
/// </summary>
public interface ICaptureDeviceService
{
    Task<IReadOnlyList<CaptureDeviceInfo>> GetDevicesAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Режимы устройства. null - устройства с таким id нет.
    /// </summary>
    /// <exception cref="CaptureDeviceBusyException">Устройство занято другим приложением или недоступно</exception>
    Task<CaptureDeviceDetails?> GetDetailsAsync(string id, CancellationToken cancellationToken);

    /// <summary>
    /// JPEG-снимок видеоустройства. null - устройства с таким id нет.
    /// </summary>
    /// <exception cref="CaptureDeviceBusyException"/>
    /// <exception cref="CaptureModeNotSupportedException"/>
    /// <exception cref="CaptureThrottledException"/>
    /// <exception cref="TimeoutException"/>
    Task<DeviceSnapshot?> GetSnapshotAsync(string id, VideoModeRequest mode, CancellationToken cancellationToken);
}
