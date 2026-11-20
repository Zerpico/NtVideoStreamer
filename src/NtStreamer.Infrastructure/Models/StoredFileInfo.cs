namespace NtStreamer.Infrastructure.Models;

public sealed record StoredFileInfo(
    Guid Id,
    string Filename,
    string MimeType,
    long Length,
    DateTime UploadDate,
    StoredMediaInfo? MediaInfo = null,
    byte[]? Thumbnail = null);
