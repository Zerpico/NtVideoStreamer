namespace NtStreamer.SDK.Models.Responses;

public sealed class ChannelInfoResponse
{
    public string Path { get; set; } = "";
    public bool Enabled { get; set; }
    public bool IsActive { get; set; }
    public SourceConfigInfoResponse? Source { get; set; }
    public IReadOnlyList<TrackInfoResponse>? Tracks { get; set; }
}
