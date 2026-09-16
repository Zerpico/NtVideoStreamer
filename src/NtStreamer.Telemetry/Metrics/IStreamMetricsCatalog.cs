using NtStreamer.Core.Abstractions;
using NtStreamer.Telemetry.Channels;

namespace NtStreamer.Telemetry.Metrics;

/// <summary>
/// Готовый (уже посчитанный) снимок метрик одного канала. Строится агрегатором из
/// накопленных событий и отдаётся потребителям без вычислений на лету.
/// </summary>
public interface IChannelMetricsSnapshot
{
    string Channel { get; }

    /// <summary>Плоский вид метрик канала-стадии (delivery) — совместимость с текущим REST API.</summary>
    IReadOnlyList<TrackMetrics> Tracks { get; }

    /// <summary>Полный многостадийный вид: по одной записи на (трек, стадия). Источник для OTel.</summary>
    IReadOnlyList<StageTrackMetrics> Stages { get; }

    /// <summary>Метаданные треков (кодек/геометрия) — для info-метрики в OTel.</summary>
    IReadOnlyList<TrackInfoSnapshot> TrackInfos { get; }

    /// <summary>Счётчик переподключений источника (реалтайм). 0 для файловых источников.</summary>
    long SourceReconnects { get; }

    IReadOnlyList<ISubscriberIdentity> Subscribers { get; }
}

/// <summary>
/// Каталог посчитанных метрик по всем каналам. Иммутабельный снимок, публикуемый агрегатором
/// раз в период; чтение не требует блокировок и всегда консистентно.
/// </summary>
public interface IStreamMetricsCatalog
{
    IEnumerable<IChannelMetricsSnapshot> GetChannels();
    IChannelMetricsSnapshot? TryGetChannel(string channel);
}
