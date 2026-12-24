using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.SDK.Realtime;

/// <summary>Пути realtime-хабов, общие для сервера и клиентов.</summary>
public static partial class RealtimeRoutes
{
    public const string Channels = "/hubs/channels";
}

public enum ChannelChangeKind
{
    Added,
    Updated,
    Removed,
}

/// <summary>
/// Изменение канала. <see cref="Channel"/> заполнен для Added/Updated, для Removed - null.
/// <see cref="PreviousPath"/> задан, если путь канала изменился.
/// </summary>
public sealed class ChannelChangedEvent
{
    public ChannelChangeKind Kind { get; init; }
    public string Path { get; init; } = "";
    public string? PreviousPath { get; init; }
    public ChannelInfoResponse? Channel { get; init; }
}

/// <summary>События, которые сервер шлёт клиенту хаба каналов.</summary>
public interface IChannelsClient
{
    Task ChannelChanged(ChannelChangedEvent change);
}

/// <summary>Методы хаба каналов, которые клиент вызывает на сервере.</summary>
public interface IChannelsHub
{
    Task<IReadOnlyList<ChannelInfoResponse>> GetChannels(CancellationToken cancellationToken = default);
}
