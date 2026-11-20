using System;
using System.Collections.ObjectModel;
using System.Linq;
using NtStreamer.Client.Core.Models.Channels;
using NtStreamer.SDK.Realtime;

namespace NtStreamer.Client.Core.Services.Realtime;

/// <summary>Применяет события хаба к списку каналов.</summary>
public static class ChannelListUpdater
{
    /// <summary>Применяет изменение; true - список перестроен (добавление/удаление/переименование).</summary>
    public static bool Apply(ObservableCollection<ChannelListItem> items, ChannelChangedEvent change)
    {
        bool rebuilt = false;

        if (change.PreviousPath is { } previous)
        {
            ChannelListItem? old = Find(items, previous);
            if (old is not null)
            {
                items.Remove(old);
                rebuilt = true;
            }
        }

        switch (change.Kind)
        {
            case ChannelChangeKind.Removed:
                ChannelListItem? removed = Find(items, change.Path);
                if (removed is not null)
                {
                    items.Remove(removed);
                    rebuilt = true;
                }

                break;

            case ChannelChangeKind.Added:
            case ChannelChangeKind.Updated:
                if (change.Channel is { } channel)
                {
                    ChannelListItem? item = Find(items, channel.Path);
                    if (item is null)
                    {
                        item = new ChannelListItem();
                        items.Add(item);
                        rebuilt = true;
                    }

                    item.UpdateChannel(channel);
                }

                break;
        }

        return rebuilt;
    }

    private static ChannelListItem? Find(ObservableCollection<ChannelListItem> items, string path)
    {
        return items.FirstOrDefault(i => i.Path.Equals(path, StringComparison.OrdinalIgnoreCase));
    }
}
