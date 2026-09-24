using FFmpeg.AutoGen;
using NtStreamer.Codec.Types;

namespace NtStreamer.Codec.Filter;

/// <summary>
/// No-op фильтр по умолчанию: декодированные кадры идут прямо в энкодер - транскодеру не нужна отдельная ветка "без фильтра"
/// </summary>
internal sealed class PassthroughFilter : IVideoFilter
{
    public AVHWDeviceType DeviceType => AVHWDeviceType.AV_HWDEVICE_TYPE_NONE;

    public void Configure(int width, int height, AVPixelFormat format, BufferRefWrapper? hwFramesCtx)
    {
    }

    public IReadOnlyList<MediaFrame> Process(MediaFrame frame, out bool failed)
    {
        failed = false;
        return [frame];
    }

    public void Dispose()
    {
    }
}
