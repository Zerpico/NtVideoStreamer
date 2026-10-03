namespace NtStreamer.Client.Core.Models;

public sealed record ChannelItem(string Id, string Name, string Source, string Codec, string Status, bool IsOnline);
