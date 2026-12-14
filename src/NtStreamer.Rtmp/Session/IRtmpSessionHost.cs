using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Models;

namespace NtStreamer.Rtmp.Session;

public interface IRtmpSessionHost
{
    string SessionId { get; }
    string ConnectionId { get; }

    bool ReceiveAudio { get; set; }
    bool ReceiveVideo { get; set; }
    uint WindowAckSize { get; set; }

    bool SendMessage(byte messageType, uint chunkStreamId, uint streamId, uint timestamp, ReadOnlySpan<byte> payload);
    void Disconnect();
    bool Subscribe(IMediaChannel channel, IReadOnlyList<MediaTrack> tracks);
    void Unsubscribe();
}
