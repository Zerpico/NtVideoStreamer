using NtStreamer.Client.Core.Helpers;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Client.Core.Models.Channels;

/// <summary>Строка таблицы каналов на дашборде: канал + его метрики из последнего снимка сервера.</summary>
public sealed record DashboardChannelRow(ChannelInfoResponse Channel, ChannelMetricsResponse? Metrics)
{
    public string Path => Channel.Path;

    public string SourceLabel => SourceConfigDisplay.GetSourceTypeLabel(Channel.Source);

    public string StatusText => SourceConfigDisplay.GetStatusText(Channel);

    public bool IsActive => Channel.Enabled && Channel.IsActive;

    public bool IsStarting => Channel.Enabled && !Channel.IsActive;

    public bool IsDisabled => !IsActive && !IsStarting;

    public int TrackCount => Channel.Tracks?.Count ?? 0;

    public string Bitrate => FormatHelpers.FormatBitrate(Metrics?.TotalBitrate ?? 0);

    public int Subscribers => Metrics?.Subscribers.Count ?? 0;
}