using System;
using FFmpeg.AutoGen;

namespace NtStreamer.Client.Desktop.Playback;

internal sealed unsafe class CompressedPacket : IDisposable
{
    private AVPacket* _packet;

    public CompressedPacket(
        AVPacket* packet,
        int streamIndex,
        AVMediaType mediaType,
        double ptsSeconds,
        double dtsSeconds,
        double durationSeconds,
        bool isKeyFrame,
        long generation)
    {
        _packet = packet;
        StreamIndex = streamIndex;
        MediaType = mediaType;
        PtsSeconds = ptsSeconds;
        DtsSeconds = dtsSeconds;
        DurationSeconds = durationSeconds;
        IsKeyFrame = isKeyFrame;
        Generation = generation;
        Size = packet->size;
    }

    public int StreamIndex { get; }
    public AVMediaType MediaType { get; }
    public double PtsSeconds { get; }
    public double DtsSeconds { get; }
    public double DurationSeconds { get; }
    public bool IsKeyFrame { get; }
    public long Generation { get; }
    public int Size { get; }

    public AVPacket* Packet
    {
        get
        {
            if (_packet == null)
            {
                throw new ObjectDisposedException(nameof(CompressedPacket));
            }

            return _packet;
        }
    }

    public void Dispose()
    {
        if (_packet == null)
        {
            return;
        }

        AVPacket* packet = _packet;
        ffmpeg.av_packet_free(&packet);
        _packet = null;
    }
}
