namespace NtStreamer.Infrastructure.Persistence;

public sealed class FileRecord
{
    public Guid Id { get; set; } = Guid.Empty;
    public string Filename { get; set; } = string.Empty;
    public string Filepath { get; set; } = string.Empty;
    public string MimeType { get; set; } = string.Empty;
    public long Length { get; set; }
    public DateTime UploadDate { get; set; }
    public string Sha256 { get; set; } = string.Empty;
    public string MetadataJson { get; set; } = "{}";
}
