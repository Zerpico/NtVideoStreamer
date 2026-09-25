namespace NtStreamer.Core.Abstractions;

/// <summary>
/// Реестр медиаканалов: только то, что нужно протокольным адаптерам (RTSP, RTMP, WebRTC)
/// для поиска и подписки. Producer-операции - в IProducerRegistry
/// </summary>
public interface IChannelRegistry
{
    event Action<string>? ChannelRemoved;
    /// <summary>
    /// Найти канал по пути. null - канала нет
    /// </summary>
    IMediaChannel? TryGetChannel(string path);

    /// <summary>
    /// Дождаться, пока producer прицепится к пути и треки станут готовы. Канал не создаёт:
    /// на выключенном/несуществующем пути ожидание истечёт (OperationCanceledException),
    /// а <see cref="TryGetChannel"/> продолжит отдавать null
    /// </summary>
    Task<IMediaChannel> WaitForProducerAsync(string path, TimeSpan timeout, CancellationToken cancellationToken);
}
