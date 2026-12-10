using NtStreamer.Core.Models.Devices;


namespace NtStreamer.Core.Abstractions.Devices;

/// <summary>
/// Устройства захвата всех бэкендов текущей платформы.
/// </summary>
public interface ICaptureDeviceService
{
    Task<IReadOnlyList<CaptureDeviceInfo>> GetDevicesAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Режимы устройства. null - устройства с таким id нет. Открытое устройство не открывается повторно:
    /// режимы берутся из кэша.
    /// </summary>
    /// <exception cref="CaptureDeviceBusyException">Устройство занято другим приложением или недоступно</exception>
    Task<CaptureDeviceDetails?> GetDetailsAsync(string id, CancellationToken cancellationToken);

    /// <summary> У устройства открыта сессия: одно устройство - один пользователь на сервере </summary>
    bool IsBusy(string id);

    /// <summary>
    /// JPEG-снимок видеоустройства. null - устройства с таким id нет.
    /// </summary>
    /// <exception cref="CaptureDeviceBusyException">Устройство открыто или занято другим приложением</exception>
    /// <exception cref="CaptureModeNotSupportedException"/>
    /// <exception cref="CaptureThrottledException"/>
    /// <exception cref="TimeoutException"/>
    Task<DeviceSnapshot?> GetSnapshotAsync(string id, VideoModeRequest mode, CancellationToken cancellationToken);

    /// <summary>
    /// Открыть камеру в режиме, подходящем под <paramref name="mode"/>. null - устройства с таким id нет.
    /// Из подходящих берётся самый большой кадр, затем большая частота, затем H.264 > HEVC > MJPEG > сырые.
    /// Устройство занято до <c>Dispose</c> сессии.
    /// </summary>
    /// <exception cref="CaptureDeviceBusyException">Устройство уже открыто или занято другим приложением</exception>
    /// <exception cref="CaptureModeNotSupportedException">Подходящего режима нет</exception>
    Task<IVideoCaptureSession?> OpenVideoAsync(string id, VideoModeRequest mode, CancellationToken cancellationToken);

    /// <summary>
    /// Открыть микрофон ровно в режиме <paramref name="mode"/>. null - устройства с таким id нет.
    /// Устройство занято до <c>Dispose</c> сессии.
    /// </summary>
    /// <exception cref="CaptureDeviceBusyException">Устройство уже открыто или занято другим приложением</exception>
    /// <exception cref="CaptureModeNotSupportedException"/>
    Task<IAudioCaptureSession?> OpenAudioAsync(string id, AudioCapability mode, CancellationToken cancellationToken);
}

/// <summary>
/// Открытая камера: кадры читаются блокирующим вызовом из одного потока.
/// </summary>
public interface IVideoCaptureSession : IDisposable
{
    int Width { get; }
    int Height { get; }
    VideoFormat Format { get; }
    FrameRate FrameRate { get; }

    /// <summary>
    /// Следующий кадр. Отмена гасит устройство: после неё сессию остаётся только закрыть.
    /// </summary>
    /// <exception cref="CaptureDeviceBusyException">Устройство отключено или прервало поток</exception>
    /// <exception cref="OperationCanceledException"/>
    CapturedFrame Read(CancellationToken cancellationToken);
}

/// <summary>
/// Открытый микрофон: PCM читается блокирующим вызовом из одного потока.
/// </summary>
public interface IAudioCaptureSession : IDisposable
{
    AudioCapability Mode { get; }

    /// <summary>
    /// Следующий кусок PCM. Отмена гасит устройство: после неё сессию остаётся только закрыть.
    /// </summary>
    /// <exception cref="CaptureDeviceBusyException">Устройство отключено или прервало поток</exception>
    /// <exception cref="OperationCanceledException"/>
    CapturedAudio Read(CancellationToken cancellationToken);
}