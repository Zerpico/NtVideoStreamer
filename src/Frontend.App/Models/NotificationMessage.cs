namespace NtStreamer.Frontend.Models;
public class NotificationMessage
{
    public string Title { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public NotificationType Type { get; set; }
    public DateTime Timestamp { get; set; } = DateTime.Now;
}

public enum NotificationType
{
    Success,
    Error,
    Warning,
    Info
}