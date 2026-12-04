using NtStreamer.Core.Models.Devices;

namespace NtStreamer.Core.Abstractions.Devices;

/// <summary>
/// Доступ к устройствам захвата одной подсистемы ОС (Media Foundation, V4L2, ...).
/// </summary>
public interface ICaptureDeviceBackend
{
    CaptureBackend Backend { get; }

    Task<IReadOnlyList<CaptureDeviceInfo>> EnumerateAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Открыть устройство и перечислить его режимы.
    /// </summary>
    /// <exception cref="CaptureDeviceBusyException">Устройство занято другим приложением или недоступно</exception>
    Task<CaptureDeviceDetails> GetDetailsAsync(CaptureDeviceInfo device, CancellationToken cancellationToken);

    /// <summary>
    /// Открыть видеоустройство и вернуть один кадр.
    /// </summary>
    /// <exception cref="CaptureDeviceBusyException"/>
    /// <exception cref="CaptureModeNotSupportedException"/>
    Task<CapturedFrame> CaptureFrameAsync(CaptureDeviceInfo device, VideoModeRequest mode, CancellationToken cancellationToken);
}
