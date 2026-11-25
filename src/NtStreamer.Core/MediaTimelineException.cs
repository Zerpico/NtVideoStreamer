namespace NtStreamer.Core;

/// <summary>Невосстановимая ошибка формирования временной шкалы медиапотока.</summary>
public sealed class MediaTimelineException(string message) : InvalidOperationException(message);
