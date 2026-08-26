using FFmpeg.AutoGen;
using NtStreamer.Codec.Transcoder.Types;
using NtStreamer.Codec.Transcoder.Utils;

namespace NtStreamer.Codec.Transcoder.Hardware;

/// <summary>
/// Owns and caches hardware device contexts (CUDA / QSV / ...). A single device context is shared by every decoder,
/// filter and encoder that runs on that device, which is what allows the hardware frames pool to be reused and
/// cross-device copies to be avoided.
/// </summary>
public static unsafe class HardwareDeviceManager
{
    private static readonly Dictionary<AVHWDeviceType, BufferRefWrapper> DeviceContexts = new();
    private static readonly object SyncRoot = new();

    /// <summary>
    /// Returns the cached device context for <paramref name="deviceType"/>, creating it on first use.
    /// The returned wrapper is owned by the manager and must not be disposed by callers.
    /// </summary>
    public static BufferRefWrapper GetOrCreateDeviceContext(AVHWDeviceType deviceType)
    {
        lock (SyncRoot)
        {
            if (DeviceContexts.TryGetValue(deviceType, out var cached) && cached.Pointer != null)
                return cached;

            AVBufferRef* hwDeviceCtx = null;
            var ret = ffmpeg.av_hwdevice_ctx_create(&hwDeviceCtx, deviceType, null, null, 0);
            if (ret < 0)
                throw new InvalidOperationException(
                    $"Failed to create hardware device context for {deviceType}: {TranscoderUtils.AvErrorToString(ret)}");

            var wrapper = new BufferRefWrapper(hwDeviceCtx);
            DeviceContexts[deviceType] = wrapper;
            return wrapper;
        }
    }

    /// <summary> Returns true when a device context for <paramref name="deviceType"/> can be created. </summary>
    public static bool IsDeviceAvailable(AVHWDeviceType deviceType)
    {
        lock (SyncRoot)
        {
            if (DeviceContexts.TryGetValue(deviceType, out var cached) && cached.Pointer != null)
                return true;

            AVBufferRef* hwDeviceCtx = null;
            var ret = ffmpeg.av_hwdevice_ctx_create(&hwDeviceCtx, deviceType, null, null, 0);
            if (ret < 0)
                return false;

            DeviceContexts[deviceType] = new BufferRefWrapper(hwDeviceCtx);
            return true;
        }
    }

    /// <summary> Releases every cached device context. Call on application shutdown. </summary>
    public static void Cleanup()
    {
        lock (SyncRoot)
        {
            foreach (var ctx in DeviceContexts.Values)
                ctx.Dispose();

            DeviceContexts.Clear();
        }
    }
}
