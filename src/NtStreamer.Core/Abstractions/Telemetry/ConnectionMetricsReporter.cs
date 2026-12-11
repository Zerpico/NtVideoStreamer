using System.Diagnostics;
using NtStreamer.Core.Models.Delivery;
using NtStreamer.Core.Models.Telemetry;

namespace NtStreamer.Core.Abstractions.Telemetry;

/// <summary>
/// Репортёр метрик одного соединения: держит (sink, connectionId) и превращает факты
/// открыто/отправил/принял/закрыто в события. Хранение и счёт - на агрегаторе
/// </summary>
public sealed class ConnectionMetricsReporter
{
    private readonly IMetricsSink? _sink;

    public ConnectionMetricsReporter(IMetricsSink? sink, string connectionId)
    {
        _sink = sink;
        ConnectionId = connectionId;
    }

    /// <summary>Id соединения (идёт в ISubscriberIdentity.ConnectionId подписчика)</summary>
    public string ConnectionId { get; }

    /// <summary>Соединение открыто: разово сообщить протокол и адрес</summary>
    public void Opened(StreamTransport protocol, string remoteEndPoint) => _sink?.Record(new ConnectionOpenedMetric
    {
        ConnectionId = ConnectionId,
        TimestampTicks = Stopwatch.GetTimestamp(),
        Protocol = protocol,
        RemoteEndPoint = remoteEndPoint
    });

    /// <summary>Отправлено клиенту bytes байт</summary>
    public void Sent(int bytes) => _sink?.Record(new ConnectionSendMetric
    {
        ConnectionId = ConnectionId,
        TimestampTicks = Stopwatch.GetTimestamp(),
        Bytes = bytes
    });

    /// <summary>Принято от клиента bytes байт (управляющий трафик)</summary>
    public void Received(int bytes) => _sink?.Record(new ConnectionReceiveMetric
    {
        ConnectionId = ConnectionId,
        TimestampTicks = Stopwatch.GetTimestamp(),
        Bytes = bytes
    });

    /// <summary>Соединение закрыто - агрегатор очистит его ячейку</summary>
    public void Closed() => _sink?.Record(new ConnectionClosedMetric
    {
        ConnectionId = ConnectionId,
        TimestampTicks = Stopwatch.GetTimestamp()
    });
}
