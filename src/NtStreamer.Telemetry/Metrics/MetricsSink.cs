using Microsoft.Extensions.Options;
using NtStreamer.Core.Abstractions.Telemetry;
using NtStreamer.Telemetry.Configuration;
using System.Threading;
using System.Threading.Channels;
using ChannelFactory = System.Threading.Channels.Channel;

namespace NtStreamer.Telemetry.Metrics;

/// <summary>
/// Приёмник событий телеметрии: складывает их в ограниченную очередь и сразу возвращается.
/// При переполнении событие отбрасывается (режим DropWrite) с инкрементом счётчика дропов -
/// горячий путь публикации никогда не блокируется. Чтение очереди - за агрегатором.
/// </summary>
public sealed class MetricsSink : IMetricsSink
{
    private readonly Channel<IMetricEvent> _channel;
    private volatile bool _enabled;
    private long _dropped;

    public MetricsSink(IOptionsMonitor<TelemetryConfig> config)
    {
        _enabled = config.CurrentValue.Enabled;

        // Флаг читается на каждый пакет: не ходим в OptionsMonitor (ConcurrentDictionary)
        // в горячем пути, а обновляем его только при смене конфигурации.
        config.OnChange((updated, _) => _enabled = updated.Enabled);

        // Ёмкость очереди фиксируется на старте: bounded-канал нельзя переразмерить в рантайме.
        var capacity = Math.Max(1, config.CurrentValue.EventQueueCapacity);
        _channel = ChannelFactory.CreateBounded<IMetricEvent>(
            new BoundedChannelOptions(capacity)
            {
                FullMode = BoundedChannelFullMode.DropWrite,
                SingleReader = true,
                SingleWriter = false
            },
            itemDropped: _ => Interlocked.Increment(ref _dropped));
    }

    /// <summary> События, отброшенные из-за переполнения очереди (само по себе - метрика перегрузки) </summary>
    public long DroppedEventCount => Interlocked.Read(ref _dropped);

    public void Record<T>(T evt) where T : struct, IMetricEvent
    {
        // Общий выключатель телеметрии (горячий): при Enabled=false события не принимаются вовсе -
        // накопление, расчёт и снимок останавливаются целиком, а не только битрейт.
        if (!_enabled)
            return;

        // TryWrite на bounded+DropWrite не блокирует: при заполнении входящее событие отбрасывается,
        // потерю считает itemDropped
        _channel.Writer.TryWrite(evt);
    }

    /// <summary> Читатель очереди - для агрегатора, не для внешних потребителей </summary>
    internal ChannelReader<IMetricEvent> Reader => _channel.Reader;
}
