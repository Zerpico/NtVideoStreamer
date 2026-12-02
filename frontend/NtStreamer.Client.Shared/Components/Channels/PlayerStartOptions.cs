namespace NtStreamer.Client.Shared.Components.Channels;

// Concrete interop DTOs. Anonymous types are not reliably serializable by
// System.Text.Json in trimmed/AOT Blazor builds because their compiler-generated
// constructor parameters have no names.
internal sealed class PlayerStartOption
{
    public string Id { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
    public string Transport { get; set; } = string.Empty;
    public string? Container { get; set; }
    public PlayerStartTrack[] Tracks { get; set; } = Array.Empty<PlayerStartTrack>();
}

internal sealed class PlayerStartTrack
{
    public int Index { get; set; }
    public string MediaType { get; set; } = string.Empty;
    public string? CodecHint { get; set; }
}
