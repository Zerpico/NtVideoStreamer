namespace NtStreamer.Rtmp.Protocol;

public readonly record struct RtmpMessage(uint ChunkStreamId, uint Timestamp, byte Type, uint StreamId, byte[] Payload)
{
    public static RtmpMessage Empty { get; } = new(0, 0, 0, 0, []);
}
