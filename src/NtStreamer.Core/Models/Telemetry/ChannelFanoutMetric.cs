using NtStreamer.Core.Abstractions.Telemetry;

namespace NtStreamer.Core.Models.Telemetry;

/// <summary>
/// Время раздачи одного пакета подписчикам канала (тики Stopwatch). Отдельное событие, потому
/// что throughput пакета уже учтён в <see cref="ChannelPacketMetric"/>: иначе повторный учёт
/// удвоил бы items/bytes стадии channel.
/// </summary>
public readonly struct ChannelFanoutMetric : IChannelMetricEvent
{
    public required string Channel { get; init; }
    public required int TrackIndex { get; init; }
    public required long TimestampTicks { get; init; }

    /// <summary> Сколько подписчиков реально приняли пакет в свои очереди. </summary>
    public required int Subscribers { get; init; }

    public required long DurationTicks { get; init; }
}
