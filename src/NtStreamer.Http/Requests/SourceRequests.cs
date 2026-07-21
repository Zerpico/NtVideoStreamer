namespace NtStreamer.Http.Requests;

public sealed class AddSourceRequest
{
    public required string Type { get; init; }
    public required string Path { get; init; }
    public bool Enabled { get; init; } = true;
    public string? FilePath { get; init; }
    public bool? Loop { get; init; }
    public int? Width { get; init; }
    public int? Height { get; init; }
    public int? Fps { get; init; }
}

public sealed class UpdateSourceRequest
{
    public required string Type { get; init; }
    public required string Path { get; init; }
    public bool Enabled { get; init; } = true;
    public string? FilePath { get; init; }
    public bool? Loop { get; init; }
    public int? Width { get; init; }
    public int? Height { get; init; }
    public int? Fps { get; init; }
}
