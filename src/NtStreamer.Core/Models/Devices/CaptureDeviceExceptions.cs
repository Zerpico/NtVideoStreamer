namespace NtStreamer.Core.Models.Devices;

/// <summary> Устройство занято другим приложением или доступ к нему запрещён </summary>
public sealed class CaptureDeviceBusyException(string message, Exception? innerException = null)
    : Exception(message, innerException);

/// <summary> Нет запрошенного режима или операция не подходит устройству </summary>
public sealed class CaptureModeNotSupportedException(string message) : Exception(message);

/// <summary> Слишком частые запросы к устройству </summary>
public sealed class CaptureThrottledException(string message, TimeSpan retryAfter) : Exception(message)
{
    public TimeSpan RetryAfter { get; } = retryAfter;
}
