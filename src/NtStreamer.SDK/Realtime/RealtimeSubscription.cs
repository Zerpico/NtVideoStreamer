using System.Threading;

namespace NtStreamer.SDK.Realtime;

/// <summary>Подписка на события хаба; последняя отписка закрывает соединение.</summary>
internal sealed class RealtimeSubscription : IDisposable
{
    private RealtimeClient? _owner;

    public RealtimeSubscription(
        RealtimeClient owner,
        Action<ChannelChangedEvent> onChanged,
        Action? onReconnected)
    {
        _owner = owner;
        OnChanged = onChanged;
        OnReconnected = onReconnected;
    }

    public Action<ChannelChangedEvent> OnChanged { get; }

    public Action? OnReconnected { get; }

    public void Dispose() => Interlocked.Exchange(ref _owner, null)?.Unsubscribe(this);
}
