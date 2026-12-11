namespace NtStreamer.SDK.Models.Responses;

public enum ChannelPhase
{
    Disabled,
    Starting,
    Live,
    Reconnecting,
    Stopped
}

public sealed record ChannelProblem(string Code, string Message);

public sealed record ChannelStatus(ChannelPhase Phase, ChannelProblem? Problem = null, DateTimeOffset? NextAttemptAt = null);

public sealed class ChannelInfoResponse
{
    public string Path { get; set; } = "";
    public bool Enabled { get; set; }
    public ChannelStatus Status { get; set; } = new(ChannelPhase.Disabled);
    public SourceConfig? Source { get; set; }
    public IReadOnlyList<TrackInfoResponse>? Tracks { get; set; }
}
