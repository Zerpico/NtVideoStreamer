using FFmpeg.AutoGen;
using NtStreamer.Core.Media;

namespace NtStreamer.Codec.Common;

/// <summary> Represents a base class of audio and video frames. </summary>
public abstract unsafe class MediaFrame : Wrapper<AVFrame>
{
    /// <summary> Initializes a new instance of the <see cref="MediaFrame"/> class </summary>
    /// <param name="frame">The <see cref="AVFrame"/> object.</param>
    public MediaFrame(AVFrame* frame)
        : base(frame)
    {
    }

    /// <summary> Gets or sets the frame PTS value in the stream time base units </summary>
    public long PresentationTimestamp
    {
        get => Pointer->pts;
        set => Pointer->pts = value;
    }

    /// <summary> Gets or sets the frame PTS value in the stream time base units. </summary>
    public long DecodingTimestamp
    {
        get => Pointer->pkt_dts;
        set => Pointer->pkt_dts = value;
    }

    /// <summary> Changes the pointer to the media frame.</summary>
    /// <param name="newFrame">The new pointer to a <see cref="AVFrame"/> object.</param>
    internal virtual void Update(AVFrame* newFrame) => UpdatePointer(newFrame);

    /// <inheritdoc/>
    protected override void OnDisposing()
    {
        if (Pointer != null)
        {
            var ptr = Pointer;
            ffmpeg.av_frame_free(&ptr);
        }
    }
}

internal static class AvFrameExtensions
{
    internal static MediaType GetMediaType(this AVFrame frame)
    {
        if (frame is { width: > 0, height: > 0 })
            return MediaType.Video;


        if (frame.ch_layout.nb_channels > 0)
            return MediaType.Audio;

        return MediaType.None;
    }
}