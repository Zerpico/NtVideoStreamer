using NtStreamer.Core.Abstractions.Telemetry;
using NtStreamer.Core.Models;
using NtStreamer.Core.Models.Delivery;
using NtStreamer.Telemetry.Abstractions;

namespace NtStreamer.Telemetry.Metrics;

/// <summary>
/// Чистые функции агрегации над иммутабельным снимком метрик: считаются на лету из
/// <see cref="IStreamMetricsCatalog"/> без промежуточных моделей и без системных OTel-типов.
/// Переиспользуются потребителями (OTel-мост, REST) вместо дублирования вычислений.
/// </summary>
public static class MetricsAggregation
{
    /// <summary>"Общий битрейт канала" = битрейт стадии публикации (что реально уходит зрителям), бит/с</summary>
    public static double ChannelPublishBitrate(IChannelMetricsSnapshot channel)
    {
        double bitrate = 0;
        foreach (var stage in channel.Stages)
            if (stage.Stage == MetricsStage.Channel)
                bitrate += stage.Bitrate;
        return bitrate;
    }

    /// <summary>Число подписчиков в разрезе протокола по всему серверу (склейка с соединением по ConnectionId)</summary>
    public static IReadOnlyDictionary<StreamTransport, int> CountSubscribersByProtocol(IStreamMetricsCatalog catalog)
    {
        var counts = new Dictionary<StreamTransport, int>();
        foreach (var channel in catalog.GetChannels())
            Accumulate(counts, channel, catalog);
        return counts;
    }

    /// <summary>Число подписчиков в разрезе протокола для одного канала</summary>
    public static IReadOnlyDictionary<StreamTransport, int> CountSubscribersByProtocol(
        IChannelMetricsSnapshot channel, IStreamMetricsCatalog catalog)
    {
        var counts = new Dictionary<StreamTransport, int>();
        Accumulate(counts, channel, catalog);
        return counts;
    }

    private static void Accumulate(
        Dictionary<StreamTransport, int> counts, IChannelMetricsSnapshot channel, IStreamMetricsCatalog catalog)
    {
        foreach (var sub in channel.Subscribers)
        {
            var protocol = ProtocolOf(catalog, sub.ConnectionId);
            counts[protocol] = counts.GetValueOrDefault(protocol) + 1;
        }
    }

    private static StreamTransport ProtocolOf(IStreamMetricsCatalog catalog, string connectionId) =>
        catalog.TryGetConnection(connectionId)?.Protocol ?? StreamTransport.Unknown;
}
