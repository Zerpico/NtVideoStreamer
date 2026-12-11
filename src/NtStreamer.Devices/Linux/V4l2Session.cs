using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using NtStreamer.Core.Abstractions.Devices;
using NtStreamer.Core.Models.Devices;
using static NtStreamer.Devices.Linux.V4l2Native;
using Buffer = NtStreamer.Devices.Linux.V4l2Native.Buffer;

namespace NtStreamer.Devices.Linux;

internal sealed class V4l2Session : IVideoCaptureSession
{
    private readonly SafeFileHandle _fd;
    private readonly List<(nint Address, uint Length)> _buffers = [];
    private readonly int _stride;
    private bool _streaming;
    public int Width { get; }
    public int Height { get; }
    public VideoFormat Format { get; }
    public FrameRate FrameRate { get; }

    public V4l2Session(SafeFileHandle fd, VideoMode mode, uint fourcc)
    {
        _fd = fd;
        Width = mode.Width; Height = mode.Height; Format = mode.Format; FrameRate = mode.FrameRate;
        try
        {
            var fmt = new V4l2Native.Format { Type = Capture, Width = (uint)Width, Height = (uint)Height, Fourcc = fourcc };
            Check(fd, 5, ref fmt); // S_FMT
            var param = new StreamParam { Type = Capture, Num = (uint)FrameRate.Denominator, Den = (uint)FrameRate.Numerator };
            Check(fd, 22, ref param); // S_PARM
            if (fmt.Width != Width || fmt.Height != Height || fmt.Fourcc != fourcc || param.Num == 0 || Math.Abs((double)param.Den / param.Num - FrameRate.Value) >= 0.01)
                throw new CaptureModeNotSupportedException($"V4L2 did not accept {mode}");
            _stride = fmt.Stride;
            var request = new RequestBuffers { Count = 4, Memory = MmapMemory, Type = Capture };
            Check(fd, 8, ref request);
            for (uint i = 0; i < request.Count; i++)
            {
                var b = new Buffer { Type = Capture, Memory = MmapMemory, Index = i };
                Check(fd, 9, ref b); // QUERYBUF
                var addr = mmap(0, b.Length, 3, 1, fd, b.Offset);
                if (addr == -1) throw LinuxDevice.Error("mmap", Marshal.GetLastPInvokeError());
                _buffers.Add((addr, b.Length));
                Check(fd, 15, ref b); // QBUF
            }
        }
        catch { Dispose(); throw; }
    }

    public CapturedFrame Read(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        // Start on the capture thread, after both devices and encoders are ready.
        // Otherwise old queued frames are timestamped as if they arrived at session start.
        if (!_streaming)
        {
            uint type = Capture;
            Check(_fd, 18, ref type, 1); // STREAMON
            _streaming = true;
        }
        var p = new PollFd { Fd = _fd.DangerousGetHandle().ToInt32(), Events = 1 };
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var n = poll(ref p, 1, 100);
            if (n == 0) continue;
            if (n < 0 && Marshal.GetLastPInvokeError() == 4) continue;
            if (n < 0 || (p.Returned & (8 | 16 | 32)) != 0) throw new CaptureStreamException("V4L2 capture interrupted");
            var b = new Buffer { Type = Capture, Memory = MmapMemory };
            int error = Call(_fd, 17, ref b); // DQBUF
            if (error == 11) continue;
            if (error != 0) throw new CaptureStreamException($"V4L2 dequeue: errno {error}");
            if (b.Index >= _buffers.Count || b.Used > _buffers[(int)b.Index].Length) throw new CaptureStreamException("Invalid V4L2 buffer");
            try
            {
                if (b.Used == 0 || (b.Flags & 0x40) != 0) continue;
                var bytes = new byte[checked((int)b.Used)];
                Marshal.Copy(_buffers[(int)b.Index].Address, bytes, 0, bytes.Length);
                return new(Width, Height, Format, _stride, bytes, TimeSpan.FromTicks(b.Seconds * TimeSpan.TicksPerSecond + b.Microseconds * 10))
                { IsMonotonicTimestamp = (b.Flags & 0xe000) == 0x2000 }; // V4L2_BUF_FLAG_TIMESTAMP_MONOTONIC
            }
            finally { Check(_fd, 15, ref b); }
        }
    }
    public void Dispose()
    {
        if (_streaming) { uint type = Capture; Call(_fd, 19, ref type, 1); _streaming = false; }
        foreach (var b in _buffers) munmap(b.Address, b.Length);
        _buffers.Clear();
        _fd.Dispose();
    }
}
