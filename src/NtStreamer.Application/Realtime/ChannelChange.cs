namespace NtStreamer.Application.Realtime;

public enum ChannelChangeKind
{
    Added,
    Updated,
    Removed,
}

/// <summary>
/// Изменение канала на уровне приложения. <see cref="PreviousPath"/> задан, если путь изменился.
/// Событие лишь сигнализирует, что состояние могло измениться: актуальный снимок читает подписчик.
/// </summary>
public readonly record struct ChannelChange(
    string Path,
    ChannelChangeKind Kind,
    string? PreviousPath = null);

public interface IChannelChangeBus
{
    void Publish(ChannelChange change);
    IAsyncEnumerable<ChannelChange> ReadAllAsync(CancellationToken cancellationToken);
}
