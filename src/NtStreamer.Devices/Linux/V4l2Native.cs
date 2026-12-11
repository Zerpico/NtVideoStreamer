using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace NtStreamer.Devices.Linux;

// Linux videodev2.h, single-planar capture, LP64 ABI. The explicit unions below
// describe only the variants we use; their sizes include the kernel's reserved fields.
internal static unsafe class V4l2Native
{
    public const uint Capture = 1, MmapMemory = 1;
    [StructLayout(LayoutKind.Sequential, Size = 104)]
    public struct Capability { public fixed byte Names[80]; public uint Version, Caps, DeviceCaps; }
    [StructLayout(LayoutKind.Sequential, Size = 64)]
    public struct FmtDesc { public uint Index, Type, Flags; public fixed byte Description[32]; public uint Fourcc; }
    [StructLayout(LayoutKind.Sequential, Size = 44)]
    public struct FrameSize { public uint Index, Fourcc, Type, Width, Height; }
    [StructLayout(LayoutKind.Sequential, Size = 52)]
    public struct Interval { public uint Index, Fourcc, Width, Height, Type, Num, Den; }
    [StructLayout(LayoutKind.Explicit, Size = 208)]
    public struct Format
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(8)] public uint Width;
        [FieldOffset(12)] public uint Height;
        [FieldOffset(16)] public uint Fourcc;
        [FieldOffset(24)] public int Stride;
    }
    [StructLayout(LayoutKind.Sequential, Size = 204)]
    public struct StreamParam { public uint Type, Caps, Mode, Num, Den; }
    [StructLayout(LayoutKind.Sequential, Size = 20)]
    public struct RequestBuffers { public uint Count, Type, Memory; }
    [StructLayout(LayoutKind.Explicit, Size = 88)]
    public struct Buffer
    {
        [FieldOffset(0)] public uint Index;
        [FieldOffset(4)] public uint Type;
        [FieldOffset(8)] public uint Used;
        [FieldOffset(12)] public uint Flags;
        [FieldOffset(24)] public long Seconds;
        [FieldOffset(32)] public long Microseconds;
        [FieldOffset(60)] public uint Memory;
        [FieldOffset(64)] public uint Offset;
        [FieldOffset(72)] public uint Length;
    }
    [StructLayout(LayoutKind.Sequential)]
    public struct PollFd { public int Fd; public short Events, Returned; }
    [DllImport("libc", SetLastError = true)] private static extern int open(string path, int flags);
    [DllImport("libc", SetLastError = true)] private static extern int ioctl(SafeFileHandle fd, nuint request, void* arg);
    [DllImport("libc", SetLastError = true)] public static extern nint mmap(nint addr, nuint length, int prot, int flags, SafeFileHandle fd, long offset);
    [DllImport("libc")] public static extern int munmap(nint addr, nuint length);
    [DllImport("libc", SetLastError = true)] public static extern int poll(ref PollFd pollfd, nuint count, int timeout);

    public static SafeFileHandle Open(string path)
    {
        int fd = open(path, 2 | 0x800 | 0x80000); // RDWR | NONBLOCK | CLOEXEC
        if (fd < 0) throw LinuxDevice.Error(path, Marshal.GetLastPInvokeError());
        return new SafeFileHandle(fd, true);
    }

    // _IOC(dir, 'V', nr, sizeof(T)). Return errno for iteration (EINVAL) and nonblocking reads.
    public static int Call<T>(SafeFileHandle fd, uint nr, ref T data, uint dir = 3) where T : unmanaged
    {
        uint request = (dir << 30) | ((uint)sizeof(T) << 16) | ('V' << 8) | nr;
        fixed (T* p = &data)
        {
            int error;
            do { if (ioctl(fd, request, p) == 0) return 0; error = Marshal.GetLastPInvokeError(); } while (error == 4);
            return error;
        }
    }
    public static void Check<T>(SafeFileHandle fd, uint nr, ref T data, uint dir = 3) where T : unmanaged
    {
        var error = Call(fd, nr, ref data, dir);
        if (error != 0) throw LinuxDevice.Error($"V4L2 ioctl {nr}", error);
    }
}
