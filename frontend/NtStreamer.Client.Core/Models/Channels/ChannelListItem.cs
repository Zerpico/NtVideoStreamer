using CommunityToolkit.Mvvm.ComponentModel;
using NtStreamer.Client.Core.Helpers;
using NtStreamer.SDK.Models;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Client.Core.Models.Channels;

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

    public bool IsGeneratorSource => _channel.Source is GeneratorSourceConfig;

    public bool IsFileSource => _channel.Source is FileSourceConfig;

    public bool IsActive => _channel.Enabled && _channel.IsActive;

    public bool IsStarting => _channel.Enabled && !_channel.IsActive;

    public string Bitrate => FormatHelpers.FormatBitrate(_metrics?.TotalBitrate ?? 0);

    public int Subscribers => _metrics?.Subscribers.Count ?? 0;

    /// <summary>Кодеки дорожек одной строкой для второго ряда элемента списка (без цветовых бейджей).</summary>
    public string CodecSummary => _channel.Tracks is { Count: > 0 }
        ? string.Join(" · ", _channel.Tracks.Select(t => t.CodecType))
        : "-";

    /// <summary>Фильтр поиска: скрытые элементы не удаляются из коллекции, а схлопываются.</summary>
    [ObservableProperty]
    public partial bool IsVisible { get; set; } = true;

    /// <summary>Выбран ли этот канал в мастер-режиме (подсветка строки списка).</summary>
    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    public string Protocols => _metrics is { SubscribersByProtocol.Count: > 0 }
        ? string.Join(", ", _metrics.SubscribersByProtocol.Select(kv => $"{kv.Key}: {kv.Value}"))
        : "-";

    public void Update(ChannelInfoResponse channel, ChannelMetricsResponse? metrics)
    {
        _channel = channel;
        _metrics = metrics;
        OnPropertyChanged(nameof(Path));
        OnPropertyChanged(nameof(IsGeneratorSource));
        OnPropertyChanged(nameof(IsFileSource));
        OnPropertyChanged(nameof(IsActive));
        OnPropertyChanged(nameof(IsStarting));
        OnPropertyChanged(nameof(Bitrate));
        OnPropertyChanged(nameof(Subscribers));
        OnPropertyChanged(nameof(CodecSummary));
        OnPropertyChanged(nameof(Protocols));
    }
}
