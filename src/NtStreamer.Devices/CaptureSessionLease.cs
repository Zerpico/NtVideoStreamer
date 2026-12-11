using NtStreamer.Core.Abstractions.Devices;
using NtStreamer.Core.Models.Devices;

namespace NtStreamer.Devices;

internal abstract class CaptureSessionLease(IDisposable native, Action release) : IDisposable
{
    private int _closed;
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _closed, 1) != 0) return;
        try { native.Dispose(); }
        finally { release(); }
    }
}

internal sealed class VideoSessionLease(IVideoCaptureSession session, Action release)
    : CaptureSessionLease(session, release), IVideoCaptureSession
{
    public int Width => session.Width;
    public int Height => session.Height;
    public VideoFormat Format => session.Format;
    public FrameRate FrameRate => session.FrameRate;
    public CapturedFrame Read(CancellationToken ct) => session.Read(ct);
}

internal sealed class AudioSessionLease(IAudioCaptureSession session, Action release)
    : CaptureSessionLease(session, release), IAudioCaptureSession
{
    public AudioCapability Mode => session.Mode;
    public CapturedAudio Read(CancellationToken ct) => session.Read(ct);
}
