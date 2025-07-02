using FFmpeg.AutoGen;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System;

namespace NtStreamer.Codec.MediaFrame;

public unsafe class SafeAvFrame : IDisposable
{
    public int Width { get; }
    public int Height { get; }
    public AVPixelFormat Format { get; }
    /// <summary> ticks </summary>
    public long Timestamp { get; private set; }

    private readonly AVFrame* _frame;
    private readonly byte_ptrArray4 _data;
    private readonly int_array4 _linesize;

    public SafeAvFrame(AVFrame* frame)
    {
        _frame = frame;
        Width = _frame->width;
        Height = _frame->height;
        Format = (AVPixelFormat)_frame->format;
        Timestamp = frame->pts;
    }

    public SafeAvFrame(ReadOnlySpan<byte> buffer, int width, int height, AVPixelFormat format, long timeStamp = -1)
    {
        Width = width;
        Height = height;
        Format = format;
        Timestamp = timeStamp;

        //calculate frameSize
        var frameSize = ffmpeg.av_image_get_buffer_size(format, width, height, 1);
        if (frameSize != buffer.Length)
        {
            //Logger.Log($"Invalid buffer of image with size: {buffer.Length}, width: {width}, height: {height}, format: {format}", Microsoft.Extensions.Logging.LogLevel.Error);
            throw new Exception($"Invalid buffer of image with size: {buffer.Length}, width: {width}, height: {height}, format: {format}");
        }

        //fill linesize and data (from buffer) for frame
        //fixed (byte* ptr = buffer)
        byte* ptr = (byte*)Unsafe.AsPointer(ref MemoryMarshal.GetReference(buffer));
        ffmpeg.av_image_fill_arrays(ref _data, ref _linesize, ptr, format, width, height, 1);

        //allocate avFrame and fill props and data
        _frame = ffmpeg.av_frame_alloc();
        _frame->width = Width;
        _frame->height = Height;
        _frame->format = (int)Format;

        _frame->data.UpdateFrom(_data);
        _frame->linesize.UpdateFrom(_linesize);
    }

    public SafeAvFrame(IntPtr buffer, int bufferSize, int width, int height, AVPixelFormat format, long timeStamp = -1)
    {
        if (bufferSize < 0 || width < 0 || height < 0)
            throw new ArgumentOutOfRangeException("bufferSize, width и height должны быть положительными");

        Width = width;
        Height = height;
        Format = format;
        Timestamp = timeStamp;

        //calculate frameSize
        var frameSize = ffmpeg.av_image_get_buffer_size(format, width, height, 1);
        if (frameSize != bufferSize)
        {
            //Logger.Log($"Invalid buffer of image with size: {bufferSize}, width: {width}, height: {height}, format: {format}", Microsoft.Extensions.Logging.LogLevel.Error);
            throw new Exception($"Invalid buffer of image with size: {bufferSize}, width: {width}, height: {height}, format: {format}");
        }

        //fill linesize and data (from buffer) for frame
        ffmpeg.av_image_fill_arrays(ref _data, ref _linesize, (byte*)buffer.ToPointer(), format, width, height, 1);

        //allocate avFrame and fill props and data
        _frame = ffmpeg.av_frame_alloc();
        _frame->width = Width;
        _frame->height = Height;
        _frame->format = (int)Format;

        _frame->data.UpdateFrom(_data);
        _frame->linesize.UpdateFrom(_linesize);
    }


    public AVFrame* Convert()
    {
        _frame->pts = Timestamp;
        return _frame;
    }

    public byte[] GetData()
    {
        var frameSize = ffmpeg.av_image_get_buffer_size((AVPixelFormat)_frame->format, _frame->width, _frame->height, 1);
        if (frameSize < 0)
            throw new Exception("Error while get buffer size frame");
        byte[] data = new byte[frameSize];

        byte_ptrArray4 srcData = new();
        int_array4 srcLinesize = new();
        srcData.UpdateFrom(_frame->data);
        srcLinesize.UpdateFrom(_frame->linesize);

        fixed (byte* ptr = data)
        {
            int ret = ffmpeg.av_image_copy_to_buffer(ptr, frameSize, srcData, srcLinesize, (AVPixelFormat)_frame->format, _frame->width, _frame->height, 1);
            if (ret < 0)
                throw new Exception("Error while copy frame to buffer");
        }
        return data;
    }

    public int GetBufferSize()
    {
        return ffmpeg.av_image_get_buffer_size((AVPixelFormat)_frame->format, _frame->width, _frame->height, 1);
    }

    public void Dispose()
    {
        if (_frame != null)
        {
            fixed (AVFrame** ptr = &_frame) ffmpeg.av_frame_free(ptr);
        }
    }
}