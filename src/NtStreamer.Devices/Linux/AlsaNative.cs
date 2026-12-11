using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace NtStreamer.Devices.Linux;

internal static class AlsaNative
{
    private const string Lib = "libasound.so.2";
    internal sealed class Pcm : SafeHandleZeroOrMinusOneIsInvalid
    {
        public Pcm() : base(true) { }
        protected override bool ReleaseHandle() => snd_pcm_close(handle) >= 0;
    }
    [DllImport(Lib)] private static extern int snd_pcm_open(out Pcm pcm, string name, int stream, int flags);
    [DllImport(Lib)] private static extern int snd_pcm_close(nint pcm);
    [DllImport(Lib)] public static extern int snd_pcm_hw_params_malloc(out nint p);
    [DllImport(Lib)] public static extern void snd_pcm_hw_params_free(nint p);
    [DllImport(Lib)] public static extern int snd_pcm_hw_params_any(Pcm pcm, nint p);
    [DllImport(Lib)] public static extern int snd_pcm_hw_params_set_access(Pcm pcm, nint p, int access);
    [DllImport(Lib)] public static extern int snd_pcm_hw_params_set_format(Pcm pcm, nint p, int format);
    [DllImport(Lib)] public static extern int snd_pcm_hw_params_set_channels(Pcm pcm, nint p, uint channels);
    [DllImport(Lib)] public static extern int snd_pcm_hw_params_test_rate(Pcm pcm, nint p, uint rate, int dir);
    [DllImport(Lib)] public static extern int snd_pcm_set_params(Pcm pcm, int format, int access, uint channels, uint rate, int resample, uint latencyUs);
    [DllImport(Lib)] public static extern nint snd_pcm_readi(Pcm pcm, [Out] byte[] bytes, nuint frames);
    [DllImport(Lib)] public static extern int snd_pcm_wait(Pcm pcm, int timeout);
    [DllImport(Lib)] public static extern int snd_pcm_start(Pcm pcm);
    [DllImport(Lib)] public static extern int snd_pcm_prepare(Pcm pcm);
    [StructLayout(LayoutKind.Sequential)]
    internal struct Timespec { public nint Seconds, Nanoseconds; }
    [DllImport(Lib)] public static extern int snd_pcm_htimestamp(Pcm pcm, out nuint available, out Timespec timestamp);
    [DllImport(Lib)] private static extern int snd_pcm_sw_params_malloc(out nint p);
    [DllImport(Lib)] private static extern void snd_pcm_sw_params_free(nint p);
    [DllImport(Lib)] private static extern int snd_pcm_sw_params_current(Pcm pcm, nint p);
    [DllImport(Lib)] private static extern int snd_pcm_sw_params_set_tstamp_mode(Pcm pcm, nint p, int mode);
    [DllImport(Lib)] private static extern int snd_pcm_sw_params_set_tstamp_type(Pcm pcm, nint p, int type);
    [DllImport(Lib)] private static extern int snd_pcm_sw_params(Pcm pcm, nint p);

    public static void EnableCaptureTimestamps(Pcm pcm)
    {
        void Check(int result) { if (result < 0) throw LinuxDevice.Error("ALSA monotonic timestamps", -result); }
        Check(snd_pcm_sw_params_malloc(out var p));
        try
        {
            Check(snd_pcm_sw_params_current(pcm, p));
            Check(snd_pcm_sw_params_set_tstamp_mode(pcm, p, 1)); // ENABLE
            Check(snd_pcm_sw_params_set_tstamp_type(pcm, p, 1)); // MONOTONIC, not REALTIME or MONOTONIC_RAW
            Check(snd_pcm_sw_params(pcm, p));
        }
        finally { snd_pcm_sw_params_free(p); }
    }
    public const int Interleaved = 3;
    public static Pcm Open(string name)
    {
        int result = snd_pcm_open(out var pcm, name, 1, 1); // CAPTURE | NONBLOCK
        if (result < 0) throw LinuxDevice.Error(name, -result);
        return pcm;
    }
}
