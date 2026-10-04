using CommunityToolkit.Mvvm.ComponentModel;
using NtStreamer.Client.Core.Helpers;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Client.Core.Models;

/// <summary>
/// Канал на странице диагностики: подписи из последнего снимка + история для графиков пайплайна.
/// Обновляется на месте при каждом тике поллинга, разворот (расширенная карточка) сохраняется.
/// </summary>
public sealed partial class DiagnosticsChannelRow : ObservableObject
{
    private ChannelMetricsResponse _metrics = null!;

    /// <summary>История метрик сервера (задаёт VM) - источник точек графиков пайплайна.</summary>
    public MetricsHistory? History { get; internal set; }

    /// <summary>Режим графиков пайплайна (задаёт VM); меняется переключателем на странице.</summary>
    public ChartMode Mode { get; internal set; } = ChartMode.Latency;

    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    public ChannelMetricsResponse Metrics => _metrics;

    public string Path => _metrics.ChannelPath;

    public string Bitrate => FormatHelpers.FormatBitrate(_metrics.TotalBitrate);

    public int SubscriberCount => _metrics.Subscribers.Count;

    public string Protocols => _metrics.SubscribersByProtocol.Count > 0
        ? string.Join(", ", _metrics.SubscribersByProtocol.Select(kv => $"{kv.Key}: {kv.Value}"))
        : "-";

    /// <summary>Сумма ошибок стадий по всем трекам (для бейджа на заголовке).</summary>
    public long TotalErrors => _metrics.Tracks.Sum(t => t.Stages.Sum(s => s.Errors));

    /// <summary>Треки с подписями и строками стадий для развёрнутой карточки.</summary>
    public IReadOnlyList<PipelineTrackRow> Tracks =>
        _metrics.Tracks.Select(BuildTrack).ToArray();

    /// <summary>Обновить из свежего снимка; разворачивающая карточка и история сохраняются.</summary>
    public void Update(ChannelMetricsResponse metrics)
    {
        _metrics = metrics;
        OnPropertyChanged(nameof(Metrics));
        OnPropertyChanged(nameof(Path));
        OnPropertyChanged(nameof(Bitrate));
        OnPropertyChanged(nameof(SubscriberCount));
        OnPropertyChanged(nameof(Protocols));
        OnPropertyChanged(nameof(TotalErrors));
        OnPropertyChanged(nameof(Tracks));
    }

    /// <summary>Обновить режим графиков и уведомить развёрнутые карточки (они перерисуются).</summary>
    internal void UpdateMode(ChartMode mode)
    {
        Mode = mode;
        OnPropertyChanged(nameof(Mode));
    }

    private static PipelineTrackRow BuildTrack(TrackMetricsResponse track)
    {
        var stages = track.Stages.Select(s => PipelineStageRow.From(
            StagePalette.SeriesName(s.Stage),
            StagePalette.ColorOf(s.Stage),
            s.Bitrate,
            s.AvgDuration,
            s.Errors)).ToArray();

        return new PipelineTrackRow(
            track.TrackIndex,
            TypeLabel(track),
            CodecDisplay.GetName(track.Codec),
            Details(track),
            track.Stages.Sum(s => s.Errors),
            stages);
    }

    private static string TypeLabel(TrackMetricsResponse track) => track switch
    {
        VideoTrackMetricsResponse => "Видео",
        AudioTrackMetricsResponse => "Аудио",
        GenericTrackMetricsResponse => "Трек",
        _ => "Трек",
    };

    private static string Details(TrackMetricsResponse track) => track switch
    {
        VideoTrackMetricsResponse v => $"{v.Width}×{v.Height}" + (v.FrameRate > 0 ? $" @ {v.FrameRate:0.##} fps" : ""),
        AudioTrackMetricsResponse a => $"{a.SampleRate} Гц, {a.Channels} кан.",
        _ => "",
    };
}