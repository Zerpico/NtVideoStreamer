using Microsoft.Extensions.Options;
using NtStreamer.Core.Abstractions.Telemetry;
using NtStreamer.Telemetry.Configuration;
using System.Threading;
using System.Threading.Channels;
using ChannelFactory = System.Threading.Channels.Channel;

namespace NtStreamer.Telemetry.Metrics;

/// <summary>
/// Приёмник событий телеметрии: складывает их в ограниченную очередь и сразу возвращается.
/// При переполнении событие отбрасывается (режим DropWrite) с инкрементом счётчика дропов —
/// горячий путь публикации никогда не блокируется. Чтение очереди — за агрегатором.
/// </summary>
public sealed class MetricsSink : IMetricsSink
{
    private readonly Channel<IMetricEvent> _channel;
    private readonly IOptionsMonitor<TelemetryConfig> _config;
    private long _dropped;

    public MetricsSink(IOptionsMonitor<TelemetryConfig> config)
    {
        _config = config;

        // Ёмкость очереди фиксируется на старте: bounded-канал нельзя переразмерить в рантайме.
        var capacity = Math.Max(1, config.CurrentValue.EventQueueCapacity);
        _channel = ChannelFactory.CreateBounded<IMetricEvent>(
            new BoundedChannelOptions(capacity)
            {
                FullMode = BoundedChannelFullMode.DropWrite,
                SingleReader = true,
                SingleWriter = false
            });
    }

    /// <summary>Число событий, отброшенных из-за переполнения очереди (само по себе — метрика перегрузки).</summary>
    public long DroppedEventCount => Interlocked.Read(ref _dropped);

    public void Record(IMetricEvent evt)
    {
        if (evt is null)
            return;

        // Общий выключатель телеметрии (горячий): при Enabled=false события не принимаются вовсе —
        // накопление, расчёт и снимок останавливаются целиком, а не только битрейт.
        if (!_config.CurrentValue.Enabled)
            return;

        // TryWrite на bounded+DropWrite не блокирует: при заполнении отбрасывает входящее
        // событие и возвращает false — считаем это перегрузкой (потерей метрики).
        if (!_channel.Writer.TryWrite(evt))
            Interlocked.Increment(ref _dropped);
    }

    /// <summary>Читатель очереди — используется агрегатором. Не для внешних потребителей.</summary>
    internal ChannelReader<IMetricEvent> Reader => _channel.Reader;
}
