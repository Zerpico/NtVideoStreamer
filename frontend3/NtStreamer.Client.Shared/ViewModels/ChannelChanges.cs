using NtStreamer.SDK.Models.Responses;
using NtStreamer.SDK.Realtime;

namespace NtStreamer.Client.Shared.ViewModels;

public static class ChannelChanges
{
    public static IReadOnlyList<ChannelInfoResponse> Apply(IReadOnlyList<ChannelInfoResponse> channels, ChannelChangedEvent change)
    {
        var index = channels.ToList().FindIndex(c => c.Path == (change.PreviousPath ?? change.Path));
        var list = channels.Where(c => c.Path != change.Path && c.Path != change.PreviousPath).ToList();
        if (change.Kind != ChannelChangeKind.Removed && change.Channel is { } channel)
            list.Insert(index < 0 ? list.Count : Math.Min(index, list.Count), channel);
        return list;
    }
}
