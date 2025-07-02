using FFmpeg.AutoGen;

namespace NtStreamer.Codec.MediaFrame;

public unsafe class SafeAvPacket : IDisposable
{
    public long Timestamp { get; private set; }
    public bool IsKey { get; private set; }
    public byte[] Data { get; private set; }

    public SafeAvPacket(byte[] data, long timestamp, bool isKeyFrame)
    {
        Data = data;
        Timestamp = timestamp;
        IsKey = isKeyFrame;
    }

    public SafeAvPacket(AVPacket* packet)
    {
        if (packet == null || packet->data == null)
            throw new ArgumentNullException(nameof(packet));

        Timestamp = packet->pts;
        IsKey = packet->flags == ffmpeg.AV_PKT_FLAG_KEY;
        Data = new Span<byte>(packet->data, packet->size).ToArray();
    }

    public void Dispose()
    {

    }
}