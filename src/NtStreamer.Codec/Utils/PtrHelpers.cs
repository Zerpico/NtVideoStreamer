using System.Runtime.InteropServices;
using System.Text;
using FFmpeg.AutoGen;

namespace NtStreamer.Codec.Utils;

public static class PtrHelpers
{
    private static int _uniqueId;
    public static int GetUniqueId() { Interlocked.Increment(ref _uniqueId); return _uniqueId; }

    public static unsafe string? BytePtrToStringUtf8(byte* bytePtr)
    {
        return Marshal.PtrToStringUTF8((nint)bytePtr);
    }

    public static unsafe string? BytePtrToStringUtf8(IntPtr ptr)
    {
        return Marshal.PtrToStringUTF8(ptr);
    }

    public static unsafe string AvErrorToString(int error)
    {
        const int bufferSize = 5 * 1024;
        byte* buffer = stackalloc byte[bufferSize];
        ffmpeg.av_strerror(error, buffer, bufferSize);
        return Marshal.PtrToStringUTF8((nint)buffer) ?? string.Empty;
    }

    public static string ToHexadecimal(byte[] bytes)
    {
        StringBuilder hexBuilder = new();
        for (int i = 0; i < bytes.Length; i++)
        {
            hexBuilder.Append(bytes[i].ToString("x2"));
        }
        return hexBuilder.ToString();
    }

    public static void ThrowIfCode(int ret)
    {
        if (ret == ffmpeg.AVERROR(ffmpeg.EAGAIN))
        {
            var msg = AvErrorToString(ret);
            //Logger.Log(msg, Microsoft.Extensions.Logging.LogLevel.Error);
            Console.WriteLine("Error: {0}", msg);
            throw new Exception(msg);
        }
    }
}