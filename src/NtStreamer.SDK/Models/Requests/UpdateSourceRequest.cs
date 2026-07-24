namespace NtStreamer.SDK.Models.Requests;

public sealed class UpdateSourceRequest
{
    public required string Type { get; set; }
    public required string Path { get; set; }
    public bool Enabled { get; set; } = true;
    public string? FilePath { get; set; }
    public bool? Loop { get; set; }
    public int? Width { get; set; }
    public int? Height { get; set; }
    public int? Fps { get; set; }
}
