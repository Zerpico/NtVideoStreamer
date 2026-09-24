using FFmpeg.AutoGen;
using NtStreamer.Codec.Types;
using NtStreamer.Codec.Demuxer.FFmpegUtils;

namespace NtStreamer.Codec.Hardware;

/// <summary>
/// Владеет и кеширует hw device-контексты (CUDA/QSV/...). Один контекст на устройство шарят
/// все декодеры, фильтры и энкодеры, работающие на нём, - за счёт этого пул hw-кадров
/// переиспользуется, а копии между устройствами не нужны
/// </summary>
internal static unsafe class HardwareDeviceManager
{
    private static readonly Dictionary<AVHWDeviceType, BufferRefWrapper> DeviceContexts = new();
    private static readonly object SyncRoot = new();

    /// <summary>
    /// Возвращает кешированный device-контекст для deviceType, создавая его при первом
    /// использовании. Wrapper принадлежит менеджеру - вызывающий его не освобождает его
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
                    $"Failed to create hardware device context for {deviceType}: {StringConverter.DecodeMessage(ret)}");

            var wrapper = new BufferRefWrapper(hwDeviceCtx);
            DeviceContexts[deviceType] = wrapper;
            return wrapper;
        }
    }

    /// <summary>true, если device-контекст для deviceType можно создать</summary>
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

    /// <summary>Освобождает все кешированные device-контексты. Вызывать при завершении приложения</summary>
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
