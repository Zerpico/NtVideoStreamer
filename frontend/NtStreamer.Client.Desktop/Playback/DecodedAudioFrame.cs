using System;
using System.Buffers;
using System.Threading;

namespace NtStreamer.Client.Desktop.Playback;

internal sealed class DecodedAudioFrame : IDisposable
{
    private byte[]? _pcm;

    public DecodedAudioFrame(byte[] pcm, int length, double pts, double duration)
    {
        _pcm = pcm;
        Length = length;
        Pts = pts;
        Duration = duration;
    }

    public int Length { get; }
    public double Pts { get; }
    public double Duration { get; }

    public byte[] Pcm => _pcm ?? throw new ObjectDisposedException(nameof(DecodedAudioFrame));

    public void Dispose()
    {
        byte[]? pcm = Interlocked.Exchange(ref _pcm, null);
        if (pcm is not null)
        {
            ArrayPool<byte>.Shared.Return(pcm);
        }
    }
}
