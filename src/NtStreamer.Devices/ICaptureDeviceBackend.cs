using NtStreamer.Core.Abstractions.Devices;
using NtStreamer.Core.Models.Devices;

namespace NtStreamer.Devices;

/// <summary>
/// Доступ к устройствам захвата одной подсистемы ОС (Media Foundation, V4L2, ...).
/// Тип устройства, замок и кэш - забота <see cref="CaptureDeviceService"/>.
/// </summary>
internal interface ICaptureDeviceBackend
{
    CaptureBackend Backend { get; }

    Task<IReadOnlyList<CaptureDeviceInfo>> EnumerateAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Открыть устройство и перечислить его режимы.
    /// </summary>
    /// <exception cref="CaptureDeviceBusyException">Устройство занято другим приложением или недоступно</exception>
    Task<CaptureDeviceDetails> GetDetailsAsync(CaptureDeviceInfo device, CancellationToken cancellationToken);

}

internal enum VideoCapturePurpose { Stream, Snapshot }

internal interface IVideoCaptureBackend : ICaptureDeviceBackend
{

    /// <summary>
    /// Открыть камеру в режиме, подходящем под <paramref name="mode"/>, см. <see cref="ICaptureDeviceService.OpenVideoAsync"/>.
    /// Для снимка выбирается JPEG-совместимый режим.
    /// </summary>
    /// <exception cref="CaptureDeviceBusyException"/>
    /// <exception cref="CaptureModeNotSupportedException"/>
    Task<IVideoCaptureSession> OpenVideoAsync(CaptureDeviceInfo device, VideoModeRequest mode, VideoCapturePurpose purpose,
        CancellationToken cancellationToken);
}

internal interface IAudioCaptureBackend : ICaptureDeviceBackend
{
    /// <summary>
    /// Открыть микрофон ровно в режиме <paramref name="mode"/>. Вызывающий гарантирует, что устройство - микрофон.
    /// </summary>
    /// <exception cref="CaptureDeviceBusyException"/>
    /// <exception cref="CaptureModeNotSupportedException"/>
    Task<IAudioCaptureSession> OpenAudioAsync(CaptureDeviceInfo device, AudioCapability mode,
        CancellationToken cancellationToken);
}
