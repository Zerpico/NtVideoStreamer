using NtStreamer.Application.Abstractions;
using NtStreamer.Application.Realtime;
using NtStreamer.Http.Mappers;
using NtStreamer.SDK.Realtime;
using AppChannelChangeKind = NtStreamer.Application.Realtime.ChannelChangeKind;
using SdkChannelChangeKind = NtStreamer.SDK.Realtime.ChannelChangeKind;

namespace NtStreamer.Http.Realtime;

/// <summary>
/// Превращает сигнал об изменении в событие с актуальным снимком канала.
/// Снимок читается в момент отправки, поэтому промежуточные состояния серии операций не уходят клиенту.
/// </summary>
internal static class ChannelSnapshotService
{
    public static async Task<IReadOnlyList<ChannelChangedEvent>> CreateEventsAsync(
        ChannelChange change,
        IChannelService channels,
        CancellationToken cancellationToken)
    {
        var events = new List<ChannelChangedEvent>(2);

        if (change.Kind == AppChannelChangeKind.Removed)
        {
            AddRemoved(events, change.Path);
            return events;
        }

        ChannelState? state = await channels.GetChannelAsync(change.Path, cancellationToken).ConfigureAwait(false);
        if (state is null)
        {
            // Переименование не успело стать видимым: клиент должен убрать оба пути.
            AddRemoved(events, change.PreviousPath);
            AddRemoved(events, change.Path);
            return events;
        }

        events.Add(new ChannelChangedEvent
        {
            Kind = change.Kind == AppChannelChangeKind.Added
                ? SdkChannelChangeKind.Added
                : SdkChannelChangeKind.Updated,
            Path = state.Source.Path,
            PreviousPath = change.PreviousPath,
            Channel = DtoMapper.ToChannelInfo(state.Source, state.ActiveChannel, legacySizes: false)
        });

        return events;
    }

    private static void AddRemoved(List<ChannelChangedEvent> events, string? path)
    {
        if (string.IsNullOrEmpty(path))
            return;

        if (events.Any(e => e.Kind == SdkChannelChangeKind.Removed &&
                            e.Path.Equals(path, StringComparison.OrdinalIgnoreCase)))
            return;

        events.Add(new ChannelChangedEvent
        {
            Kind = SdkChannelChangeKind.Removed,
            Path = path
        });
    }
}
