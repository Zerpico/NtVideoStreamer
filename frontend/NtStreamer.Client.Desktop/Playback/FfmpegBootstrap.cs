using System;
using System.IO;
using System.Runtime.InteropServices;
using FFmpeg.AutoGen;

namespace NtStreamer.Client.Desktop.Playback;

internal static class FfmpegBootstrap
{
    private static readonly object Gate = new();
    private static bool _initialized;

    public static void EnsureInitialized()
    {
        lock (Gate)
        {
            if (_initialized)
            {
                return;
            }

            var os = RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
                ? "win"
                : RuntimeInformation.IsOSPlatform(OSPlatform.OSX)
                    ? "osx"
                    : "linux";
            var architecture = RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant();
            var native = Path.Combine(AppContext.BaseDirectory, "runtimes", $"{os}-{architecture}", "native");

            ffmpeg.RootPath = Directory.Exists(native) ? native : AppContext.BaseDirectory;
            DynamicallyLoadedBindings.Initialize();
            _initialized = true;
        }
    }
}
