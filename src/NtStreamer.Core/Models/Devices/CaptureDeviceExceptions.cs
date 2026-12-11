namespace NtStreamer.Core.Models.Devices;

/// <summary> Устройство занято (открыто на сервере или другим приложением) или доступ к нему запрещён </summary>
public sealed class CaptureDeviceBusyException(string message, Exception? innerException = null)
    : Exception(message, innerException)
{
    /// <summary> Устройство открыто на этом сервере </summary>
    public static CaptureDeviceBusyException InUse(string deviceName) => new($"Устройство '{deviceName}' уже используется.");
}

/// <summary> Нет запрошенного режима или операция не подходит устройству </summary>
public sealed class CaptureModeNotSupportedException(string message) : Exception(message);

public sealed class CaptureDeviceNotFoundException(string message) : IOException(message);

/// <summary>Открытый поток оборвался; для продолжения нужна новая сессия.</summary>
public sealed class CaptureStreamException(string message, Exception? inner = null) : IOException(message, inner);

/// <summary> Слишком частые запросы к устройству </summary>
public sealed class CaptureThrottledException(string message, TimeSpan retryAfter) : Exception(message)
{
    public TimeSpan RetryAfter { get; } = retryAfter;
}
