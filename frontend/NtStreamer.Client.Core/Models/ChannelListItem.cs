using CommunityToolkit.Mvvm.ComponentModel;
using NtStreamer.Client.Core.Helpers;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Client.Core.Models;

/// <summary>
/// Элемент списка каналов. Живёт в <see cref="ObservableCollection"/> и обновляется на месте при
/// каждом снимке метрик, чтобы список не мигал при пересоздании.
/// </summary>
public sealed partial class ChannelListItem : ObservableObject
{
    private ChannelInfoResponse _channel = null!;
    private ChannelMetricsResponse? _metrics;

    public ChannelInfoResponse Channel => _channel;

    public string Path => _channel.Path;

    public string SourceLabel => SourceConfigDisplay.GetSourceTypeLabel(_channel.Source);

    public string StatusText => SourceConfigDisplay.GetStatusText(_channel);

    public bool IsActive => _channel.Enabled && _channel.IsActive;

    public bool IsStarting => _channel.Enabled && !_channel.IsActive;

    public bool IsDisabled => !IsActive && !IsStarting;

    public int TrackCount => _channel.Tracks?.Count ?? 0;

    public string Bitrate => FormatHelpers.FormatBitrate(_metrics?.TotalBitrate ?? 0);

    public int Subscribers => _metrics?.Subscribers.Count ?? 0;

    public string Protocols => _metrics is { SubscribersByProtocol.Count: > 0 }
        ? string.Join(", ", _metrics.SubscribersByProtocol.Select(kv => $"{kv.Key}: {kv.Value}"))
        : "-";

    public void Update(ChannelInfoResponse channel, ChannelMetricsResponse? metrics)
    {
        _channel = channel;
        _metrics = metrics;
        OnPropertyChanged(nameof(Path));
        OnPropertyChanged(nameof(SourceLabel));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(IsActive));
        OnPropertyChanged(nameof(IsStarting));
        OnPropertyChanged(nameof(IsDisabled));
        OnPropertyChanged(nameof(TrackCount));
        OnPropertyChanged(nameof(Bitrate));
        OnPropertyChanged(nameof(Subscribers));
        OnPropertyChanged(nameof(Protocols));
    }
}