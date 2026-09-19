using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Models;
using NtStreamer.Telemetry.Metrics;

namespace NtStreamer.Telemetry.Abstractions;

/// <summary>
/// Готовый (уже посчитанный) снимок метрик одного канала. Строится агрегатором из
/// накопленных событий и отдаётся потребителям без вычислений на лету.
/// </summary>
public interface IChannelMetricsSnapshot
{
    string Channel { get; }

    /// <summary>Полный многостадийный вид: по одной записи на (трек, стадия). Источник для OTel и REST.</summary>
    IReadOnlyList<StageTrackMetrics> Stages { get; }

    /// <summary>Метаданные треков (кодек/геометрия) — для info-метрики в OTel.</summary>
    IReadOnlyList<TrackInfoSnapshot> TrackInfos { get; }

    /// <summary>Счётчик переподключений источника (реалтайм). 0 для файловых источников.</summary>
    long SourceReconnects { get; }

    IReadOnlyList<ISubscriberIdentity> Subscribers { get; }
}

/// <summary>
/// Готовый снимок метрик одного соединения подписчика (RTSP-сессия / MSE-клиент). Отдельная ось
/// от каналов: соединение живёт по своему жизненному циклу и связывается с подписчиком по
/// <c>ConnectionId</c> при чтении.
/// </summary>
public interface IConnectionMetricsSnapshot
{
    string ConnectionId { get; }
    StreamTransport Protocol { get; }
    string RemoteEndPoint { get; }
    DateTime ConnectedAt { get; }
    long BytesSent { get; }
    long BytesReceived { get; }
}

/// <summary>
/// Каталог посчитанных метрик: каналы и соединения — две оси одного иммутабельного снимка,
/// публикуемого агрегатором раз в период. Чтение не требует блокировок и всегда консистентно.
/// Склейка подписчик↔соединение выполняется потребителем по <c>ConnectionId</c>.
/// </summary>
public interface IStreamMetricsCatalog
{
    IEnumerable<IChannelMetricsSnapshot> GetChannels();
    IChannelMetricsSnapshot? TryGetChannel(string channel);

    IEnumerable<IConnectionMetricsSnapshot> GetConnections();
    IConnectionMetricsSnapshot? TryGetConnection(string connectionId);
}
