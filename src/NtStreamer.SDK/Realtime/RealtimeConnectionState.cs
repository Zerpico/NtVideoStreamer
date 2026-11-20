namespace NtStreamer.SDK.Realtime;

/// <summary>Состояние SignalR-соединения, передаваемое активным подпискам.</summary>
public enum RealtimeConnectionState
{
    Disconnected,
    Connecting,
    Connected,
    Reconnecting
}
