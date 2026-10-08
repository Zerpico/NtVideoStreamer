using CommunityToolkit.Mvvm.ComponentModel;
using NtStreamer.Client.Ui.Helpers;
using NtStreamer.SDK.Models;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Client.Ui.Models;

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

    public bool IsGeneratorSource => _channel.Source is GeneratorSourceConfig;

    public bool IsFileSource => _channel.Source is FileSourceConfig;

    public string StatusText => SourceConfigDisplay.GetStatusText(_channel);

    public bool IsActive => _channel.Enabled && _channel.IsActive;

    public bool IsStarting => _channel.Enabled && !_channel.IsActive;

    public bool IsDisabled => !IsActive && !IsStarting;

    public int TrackCount => _channel.Tracks?.Count ?? 0;

    public string Bitrate => FormatHelpers.FormatBitrate(_metrics?.TotalBitrate ?? 0);

    public int Subscribers => _metrics?.Subscribers.Count ?? 0;

    /// <summary>Кодеки дорожек одной строкой для второго ряда элемента списка (без цветовых бейджей).</summary>
    public string CodecSummary => _channel.Tracks is { Count: > 0 }
        ? string.Join(" · ", _channel.Tracks.Select(t => t.CodecType))
        : "—";

    private bool _isVisible = true;

    /// <summary>Фильтр поиска: скрытые элементы не удаляются из коллекции, а схлопываются.</summary>
    public bool IsVisible
    {
        get => _isVisible;
        set
        {
            if (_isVisible == value)
            {
                return;
            }

            _isVisible = value;
            OnPropertyChanged();
        }
    }

    private bool _isSelected;

    /// <summary>Выбран ли этот канал в мастер-режиме (подсветка строки списка).</summary>
    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value)
            {
                return;
            }

            _isSelected = value;
            OnPropertyChanged();
        }
    }

    public string Protocols => _metrics is { SubscribersByProtocol.Count: > 0 }
        ? string.Join(", ", _metrics.SubscribersByProtocol.Select(kv => $"{kv.Key}: {kv.Value}"))
        : "-";

    public void Update(ChannelInfoResponse channel, ChannelMetricsResponse? metrics)
    {
        _channel = channel;
        _metrics = metrics;
        OnPropertyChanged(nameof(Path));
        OnPropertyChanged(nameof(SourceLabel));
        OnPropertyChanged(nameof(IsGeneratorSource));
        OnPropertyChanged(nameof(IsFileSource));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(IsActive));
        OnPropertyChanged(nameof(IsStarting));
        OnPropertyChanged(nameof(IsDisabled));
        OnPropertyChanged(nameof(TrackCount));
        OnPropertyChanged(nameof(Bitrate));
        OnPropertyChanged(nameof(Subscribers));
        OnPropertyChanged(nameof(CodecSummary));
        OnPropertyChanged(nameof(Protocols));
    }
}
