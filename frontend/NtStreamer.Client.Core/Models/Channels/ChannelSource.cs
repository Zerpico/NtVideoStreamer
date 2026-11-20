namespace NtStreamer.Client.Core.Models.Channels;

public sealed record ChannelSource
{
    public string TypeLabel { get; init; } = "-";
    public string? Title { get; init; }
    public string? Summary { get; init; }
    public string? Bitrate { get; init; }
    public string? Duration { get; init; }
    public IReadOnlyList<TrackSummary> Streams { get; init; } = [];
    public TrackSummary? Video { get; init; }
    public TrackSummary? Audio { get; init; }
    public int FilterCount { get; init; }
    public bool CanTranscode { get; init; }

    public bool HasTranscoding => Video is not null || Audio is not null;
    public bool HasProcessing => HasTranscoding || FilterCount > 0;
}
