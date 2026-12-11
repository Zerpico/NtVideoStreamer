using NtStreamer.Core.Abstractions.Telemetry;
using NtStreamer.Core.Models.Delivery;

namespace NtStreamer.Core.Models.Telemetry;

/// <summary>
/// Соединение подписчика открыто (RTSP-сессия / MSE-клиент), разово несёт протокол и адрес
/// </summary>
public readonly struct ConnectionOpenedMetric : IConnectionMetricEvent
{
    public required string ConnectionId { get; init; }
    public required long TimestampTicks { get; init; }
    public required StreamTransport Protocol { get; init; }
    public required string RemoteEndPoint { get; init; }
}

/// <summary>
/// Отправка данных клиенту по соединению (горячий путь записи в сокет)
/// </summary>
public readonly struct ConnectionSendMetric : IConnectionMetricEvent
{
    public required string ConnectionId { get; init; }
    public required long TimestampTicks { get; init; }
    public required int Bytes { get; init; }
}

/// <summary>
/// Приём данных от клиента по соединению (управляющий трафик)
/// </summary>
public readonly struct ConnectionReceiveMetric : IConnectionMetricEvent
{
    public required string ConnectionId { get; init; }
    public required long TimestampTicks { get; init; }
    public required int Bytes { get; init; }
}

/// <summary>
/// Соединение закрыто - агрегатор чистит его ячейку
/// </summary>
public readonly struct ConnectionClosedMetric : IConnectionMetricEvent
{
    public required string ConnectionId { get; init; }
    public required long TimestampTicks { get; init; }
}
