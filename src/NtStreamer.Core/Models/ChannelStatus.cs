using NtStreamer.Core.Models.Devices;

namespace NtStreamer.Core.Models;

public enum ChannelPhase
{
    Disabled,
    Starting,
    Live,
    Reconnecting,
    Stopped
}

public sealed record ChannelProblem(string Code, string Message)
{
    // Сообщения публичные: пути, адреса с паролями и тексты исключений остаются в логах.
    public static ChannelProblem From(Exception error) => error switch
    {
        CaptureDeviceBusyException => new("busy", "устройство занято"),
        CaptureDeviceNotFoundException => new("not_found", "устройство не найдено"),
        FileNotFoundException or DirectoryNotFoundException => new("not_found", "файл не найден"),
        UnauthorizedAccessException => new("access_denied", "доступ запрещён"),
        CaptureModeNotSupportedException or NotSupportedException => new("unsupported", "режим источника не поддерживается"),
        CaptureStreamException or TimeoutException => new("unavailable", "поток недоступен"),
        _ => new("failed", "ошибка источника")
    };
}

public sealed record ChannelStatus(ChannelPhase Phase, ChannelProblem? Problem = null, DateTimeOffset? NextAttemptAt = null)
{
    public static readonly ChannelStatus Starting = new(ChannelPhase.Starting);
    public static readonly ChannelStatus Live = new(ChannelPhase.Live);
    public static readonly ChannelStatus Disabled = new(ChannelPhase.Disabled);
}
