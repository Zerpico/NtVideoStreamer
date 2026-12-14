using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Models;
using NtStreamer.Rtmp.Session;

namespace Rtmp.Tests.TestDoubles;

internal sealed class FakeHost : IRtmpSessionHost
{
    public List<Message> Messages { get; } = new();
    public bool Disconnected { get; private set; }
    public IReadOnlyList<MediaTrack>? Subscribed { get; private set; }
    public int SubscribeCount { get; private set; }

    public string SessionId => "test";
    public string ConnectionId => "conn";
    public bool ReceiveAudio { get; set; } = true;
    public bool ReceiveVideo { get; set; } = true;
    public uint WindowAckSize { get; set; }

    public bool SendMessage(byte messageType, uint chunkStreamId, uint streamId, uint timestamp,
        ReadOnlySpan<byte> payload)
    {
        Messages.Add(new Message(messageType, chunkStreamId, streamId, timestamp, payload.ToArray()));
        return true;
    }

    public void Disconnect() => Disconnected = true;

    public bool Subscribe(IMediaChannel channel, IReadOnlyList<MediaTrack> tracks)
    {
        SubscribeCount++;
        Subscribed = tracks;
        return true;
    }

    public void Unsubscribe() => Subscribed = null;

    public sealed record Message(byte Type, uint Csid, uint StreamId, uint Timestamp, byte[] Payload);
}
