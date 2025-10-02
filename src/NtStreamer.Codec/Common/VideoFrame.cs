using System.Drawing;
using FFmpeg.AutoGen;
using NtStreamer.Core.Media;
using NtStreamer.Core.Media.Video;

namespace NtStreamer.Codec.Common;

/// <summary> Represent a video frame. </summary>
public unsafe class VideoFrame : MediaFrame
{
    /// <summary> Initializes a new instance of the <see cref="VideoFrame"/> class with empty frame data. </summary>
    public VideoFrame()
        : base(ffmpeg.av_frame_alloc())
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="VideoFrame"/> class using existing <see cref="AVFrame"/>.
    /// </summary>
    /// <param name="frame">The video <see cref="AVFrame"/>.</param>
    public VideoFrame(AVFrame* frame)
        : base(frame)
    {
        if (frame->GetMediaType() == MediaType.Audio)
            throw new ArgumentException("Cannot create a VideoFrame instance from the AVFrame containing audio.");
    }

    /// <summary> Gets the frame dimensions. </summary>
    public Size Layout => Pointer != null ? new Size(Pointer->width, Pointer->height) : default;

    /// <summary> Gets the frame pixel format. </summary>
    public AVPixelFormat PixelFormat => Pointer != null ? (AVPixelFormat)Pointer->format : default;

    /// <summary> Creates a video frame with given dimensions and allocates a buffer for it. </summary>
    /// <param name="dimensions">The dimensions of the video frame.</param>
    /// <param name="pixelFormat">The video pixel format.</param>
    /// <returns>The new video frame.</returns>
    public static VideoFrame Create(Size dimensions, AVPixelFormat pixelFormat)
    {
        var frame = ffmpeg.av_frame_alloc();

        frame->width = dimensions.Width;
        frame->height = dimensions.Height;
        frame->format = (int)pixelFormat;

        ffmpeg.av_frame_get_buffer(frame, 32);

        return new VideoFrame(frame);
    }

    /// <summary> Creates an empty frame for decoding. </summary>
    /// <returns>The empty <see cref="VideoFrame"/>.</returns>
    public static VideoFrame CreateEmpty() => new VideoFrame();

    /// <summary> Copy frame data from ImageData <paramref name="bitmap"/> </summary>
    /// <param name="bitmap">The bitmap to convert.</param>
    public bool UpdateFromBitmap(ImageData bitmap)
    {
        if ((AVPixelFormat)bitmap.PixelFormat != PixelFormat)
            throw new ArgumentException("The bitmap pixel format doesn't match the video frame pixel format.");

        if (bitmap.ImageSize != Layout)
            throw new ArgumentException("The bitmap dimensions doesn't match the video frame dimensions.");

        var data = new byte_ptrArray4();
        var linesize = new int_array4();
        data.UpdateFrom(Pointer->data);
        linesize.UpdateFrom(Pointer->linesize);

        fixed (byte* ptr = bitmap.Data)
            return ffmpeg.av_image_fill_arrays(ref data, ref linesize, ptr, (AVPixelFormat)bitmap.PixelFormat, bitmap.ImageSize.Width, bitmap.ImageSize.Height, 4) < 0;
    }

    /// <summary> Converts this video frame to the <see cref="ImageData"/> with the specified pixel format.</summary>
    /// <returns>A <see cref="ImageData"/> instance containing converted bitmap data.</returns>
    public ImageData ToBitmap()
    {
        var bitmap = ImageData.CreatePooled(Layout, (FramePixelFormat)PixelFormat); // Rents memory for the output bitmap.
        fixed (byte* ptr = bitmap.Data)
        {
            var data = new byte_ptrArray4();
            data.UpdateFrom(Pointer->data);

            var linesize = new int_array4();
            linesize.UpdateFrom(Pointer->linesize);

            ffmpeg.av_image_copy_to_buffer(ptr, bitmap.Stride, data, linesize, PixelFormat, Layout.Width, Layout.Height, 4);
        }

        return bitmap;
    }

    /// <inheritdoc/>
    internal override unsafe void Update(AVFrame* newFrame)
    {
        if (newFrame->GetMediaType() != MediaType.Video)
        {
            throw new ArgumentException("The new frame doesn't contain video data.");
        }

        base.Update(newFrame);
    }
}
