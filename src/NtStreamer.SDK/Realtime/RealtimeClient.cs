namespace NtStreamer.SDK.Realtime;

/// <summary>
/// Фасад realtime API. Конкретные области доступны через свойства;
/// транспорт каждого hub инкапсулирован в своём клиенте.
/// </summary>
public sealed class RealtimeClient : IDisposable, IAsyncDisposable
{
    private bool _disposed;

    public RealtimeClient(Uri baseAddress)
    {
        ArgumentNullException.ThrowIfNull(baseAddress);

        Channel = new ChannelRealtimeClient(baseAddress);
        MetricChannel = new MetricChannelRealtimeClient(baseAddress);
        MetricSystem = new MetricSystemRealtimeClient(baseAddress);
    }

    /// <summary>Изменения состояния и конфигурации каналов.</summary>
    public ChannelRealtimeClient Channel { get; }

    /// <summary>Сводные и подробные метрики каналов.</summary>
    public MetricChannelRealtimeClient MetricChannel { get; }

    /// <summary>Системные метрики сервера.</summary>
    public MetricSystemRealtimeClient MetricSystem { get; }

    /// <summary>Совместимость со старым API. Используйте <see cref="Channel.SubscribeAsync"/>.</summary>
    [Obsolete("Use RealtimeClient.Channel.SubscribeAsync instead.")]
    public Task<IDisposable> SubscribeChannelsAsync(
        Action<ChannelChangedEvent> onChanged,
        Action? onReconnected = null,
        CancellationToken cancellationToken = default) =>
        Channel.SubscribeAsync(onChanged, onReconnected, cancellationToken);

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
            return;

        _disposed = true;
        await Channel.DisposeAsync().ConfigureAwait(false);
        await MetricChannel.DisposeAsync().ConfigureAwait(false);
        await MetricSystem.DisposeAsync().ConfigureAwait(false);
    }

    public void Dispose()
    {
        try
        {
            if (!DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(2)))
                System.Diagnostics.Trace.TraceWarning("Realtime client dispose timed out");
        }
        catch (AggregateException exception)
        {
            System.Diagnostics.Trace.TraceWarning($"Realtime client dispose failed: {exception.GetBaseException()}");
        }
    }
}
