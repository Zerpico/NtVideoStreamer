using System;
using System.Buffers;
using System.Threading;

namespace NtStreamer.Client.Desktop.Playback;

internal sealed class DecodedVideoFrame : IDisposable
{
    private byte[]? _pixels;

    public DecodedVideoFrame(byte[] pixels, int width, int height, double pts)
    {
        _pixels = pixels;
        Width = width;
        Height = height;
        Pts = pts;
    }

    public int Width { get; }
    public int Height { get; }
    public double Pts { get; }
    public long Epoch { get; set; }
    public int Length => Width * Height * 4;

    public byte[] Pixels => _pixels ?? throw new ObjectDisposedException(nameof(DecodedVideoFrame));

    public void Dispose()
    {
        byte[]? pixels = Interlocked.Exchange(ref _pixels, null);
        if (pixels is not null)
        {
            ArrayPool<byte>.Shared.Return(pixels);
        }
    }
}
