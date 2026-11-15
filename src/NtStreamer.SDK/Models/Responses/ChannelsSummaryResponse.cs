using NtStreamer.SDK.Models;

namespace NtStreamer.SDK.Models.Responses;

/// <summary>Компактная сводка метрик каналов без треков и стадий.</summary>
public sealed class ChannelsSummaryResponse
{
    public int TotalChannels { get; set; }
    public int TotalSubscribers { get; set; }
    public double TotalBitrate { get; set; }
    public Dictionary<StreamTransport, int> SubscribersByProtocol { get; set; } = new();
    public IReadOnlyList<ChannelMetricsSummaryResponse> Channels { get; set; } = Array.Empty<ChannelMetricsSummaryResponse>();
}

/// <summary>Лёгкие метрики одного канала для сводки ChannelsSummary.</summary>
public sealed class ChannelMetricsSummaryResponse
{
    public string ChannelPath { get; set; } = string.Empty;
    public double TotalBitrate { get; set; }
    public long SourceReconnects { get; set; }
    public int SubscriberCount { get; set; }
    public Dictionary<StreamTransport, int> SubscribersByProtocol { get; set; } = new();
}
