using FFmpeg.AutoGen;
using NtStreamer.Codec.Transcoder.Types;

namespace NtStreamer.Codec.Transcoder.Filter;

/// <summary>
/// A processing stage inserted between the decoder and the encoder.
/// <para>
/// This is the extension point for effects such as a hardware scaler or a text overlay. Implementations receive a
/// decoded frame (which may live in GPU memory) and return zero or more output frames. Keeping this an interface
/// means new filters can be added without touching the transcoder, and a filter can run on the same hardware device
/// as the decoder/encoder to avoid cross-device copies.
/// </para>
/// </summary>
public interface IVideoFilter : IDisposable
{
    /// <summary> The hardware device this filter runs on, or NONE for software. </summary>
    AVHWDeviceType DeviceType { get; }

    /// <summary>
    /// Initializes (or re-initializes) the filter for the given input frame shape. Called whenever the frame
    /// geometry, format or device changes.
    /// </summary>
    void Configure(int width, int height, AVPixelFormat format, BufferRefWrapper? hwFramesCtx);

    /// <summary>
    /// Processes a decoded frame. Ownership of <paramref name="frame"/> stays with the caller; returned frames are
    /// owned by the caller and must be disposed. May return an empty list (e.g. a filter that buffers).
    /// </summary>
    IReadOnlyList<MediaFrame> Process(MediaFrame frame, out bool failed);
}
