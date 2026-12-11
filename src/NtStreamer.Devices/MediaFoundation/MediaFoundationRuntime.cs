using System.Runtime.Versioning;
using Vortice.MediaFoundation;

namespace NtStreamer.Devices.MediaFoundation;

/// <summary>
/// MFStartup на весь процесс: один раз при первом обращении, MFShutdown - при остановке хоста.
/// Открытые <see cref="MfReader"/> держат свой счётчик MFStartup и переживают остановку хоста.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class MediaFoundationRuntime : IDisposable
{
    private readonly Lock _lock = new();
    private bool _started;
    private bool _disposed;

    public void EnsureStarted()
    {
        if (Volatile.Read(ref _started))
        {
            return;
        }

        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_started)
            {
                return;
            }

            MediaFactory.MFStartup().CheckError();
            Volatile.Write(ref _started, true);
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            if (_started)
            {
                MediaFactory.MFShutdown();
                _started = false;
            }
        }
    }
}
