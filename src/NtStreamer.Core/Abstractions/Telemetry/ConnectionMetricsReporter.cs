using System.Diagnostics;
using NtStreamer.Core.Models;
using NtStreamer.Core.Models.Telemetry;

namespace NtStreamer.Core.Abstractions.Telemetry;

/// <summary>
/// Тонкий репортёр метрик одного соединения подписчика: захватывает контекст
/// <c>(sink, connectionId)</c> и превращает факты «открыто / отправил / принял / закрыто» в
/// события <see cref="IMetricsSink"/>. Заменяет прежний mutable-объект <c>ConnectionMetrics</c>:
/// эмиттер держит репортёр, а хранение/счёт — на стороне агрегатора (push-модель).
/// </summary>
public sealed class ConnectionMetricsReporter
{
    private readonly IMetricsSink? _sink;

    public ConnectionMetricsReporter(IMetricsSink? sink, string connectionId)
    {
        _sink = sink;
        ConnectionId = connectionId;
    }

    /// <summary>Идентификатор соединения — кладётся в <c>ISubscriberIdentity.ConnectionId</c> подписчика.</summary>
    public string ConnectionId { get; }

    /// <summary>Соединение открыто: разово сообщить метаданные (протокол, адрес).</summary>
    public void Opened(StreamTransport protocol, string remoteEndPoint) => _sink?.Record(new ConnectionOpenedMetric
    {
        ConnectionId = ConnectionId,
        TimestampTicks = Stopwatch.GetTimestamp(),
        Protocol = protocol,
        RemoteEndPoint = remoteEndPoint
    });

    /// <summary>Отправлено клиенту <paramref name="bytes"/> байт.</summary>
    public void Sent(int bytes) => _sink?.Record(new ConnectionSendMetric
    {
        ConnectionId = ConnectionId,
        TimestampTicks = Stopwatch.GetTimestamp(),
        Bytes = bytes
    });

    /// <summary>Принято от клиента <paramref name="bytes"/> байт (управляющий трафик).</summary>
    public void Received(int bytes) => _sink?.Record(new ConnectionReceiveMetric
    {
        ConnectionId = ConnectionId,
        TimestampTicks = Stopwatch.GetTimestamp(),
        Bytes = bytes
    });

    /// <summary>Соединение закрыто — агрегатор очистит его ячейку.</summary>
    public void Closed() => _sink?.Record(new ConnectionClosedMetric
    {
        ConnectionId = ConnectionId,
        TimestampTicks = Stopwatch.GetTimestamp()
    });
}
