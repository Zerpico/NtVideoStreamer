namespace NtStreamer.Infrastructure.Persistence;

/// <summary>
/// Превью медиафайла отдельной таблицей: список файлов не тянет блобы, картинка
/// читается только по запросу /storage/files/{id}/thumbnail.
/// </summary>
public sealed class FileThumbnailRecord
{
    public Guid FileId { get; set; }
    public byte[] Content { get; set; } = [];
    public string ContentType { get; set; } = "image/jpeg";
    public DateTime CreatedAt { get; set; }
}
