using FFmpeg.AutoGen;
using NtStreamer.Codec.Transcoder.Types;

namespace NtStreamer.Codec.Transcoder.Filter;

/// <summary>
/// The default no-op filter: decoded frames go straight to the encoder. Used when no filter is configured, so the
/// transcoder does not need a special "no filter" code path.
/// </summary>
public sealed class PassthroughFilter : IVideoFilter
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
