using System;
using System.IO;
using System.Runtime.InteropServices;
using FFmpeg.AutoGen;

namespace NtStreamer.Client.Desktop.Playback;

internal sealed class AvioContextRead : IDisposable
{
    private readonly StreamState _state;
    private readonly GCHandle _stateHandle;

    private readonly avio_alloc_context_read_packet _readPacketCallback;
    private readonly avio_alloc_context_seek? _seekCallback;
    private unsafe AVIOContext* _avioContext;
    private bool _disposed;

    public unsafe AVIOContext* AvioContext => _avioContext;

    public unsafe AvioContextRead(Stream stream, int bufferSize = 32768)
    {
        if (stream == null)
            throw new ArgumentNullException(nameof(stream));
        if (!stream.CanRead)
            throw new ArgumentException("Stream must be readable");

        _state = new StreamState(stream);
        _stateHandle = GCHandle.Alloc(_state);

        byte* buffer = (byte*)ffmpeg.av_malloc((ulong)bufferSize);
        if (buffer == null)
        {
            _stateHandle.Free();
            throw new OutOfMemoryException("Failed to allocate AVIO buffer");
        }

        _readPacketCallback = ReadPacketNative;
        _seekCallback = stream.CanSeek ? SeekNative : null;
        _avioContext = ffmpeg.avio_alloc_context(
            buffer,
            bufferSize,
            0,
            GCHandle.ToIntPtr(_stateHandle).ToPointer(),
            _readPacketCallback,
            null,
            _seekCallback);

        if (_avioContext == null)
        {
            ffmpeg.av_free(buffer);
            _stateHandle.Free();
            throw new InvalidOperationException("Failed to create AVIOContext");
        }

        _avioContext->seekable = 0;
    }

    private static unsafe int ReadPacketNative(void* opaque, byte* buf, int bufSize)
    {
        try
        {
            var state = (StreamState?)GCHandle.FromIntPtr((IntPtr)opaque).Target;
            if (state == null)
                return ffmpeg.AVERROR_EXTERNAL;

            byte[] temp = state.GetBuffer(bufSize);
            int bytesRead = state.Stream.Read(temp, 0, bufSize);

            if (bytesRead <= 0)
                return ffmpeg.AVERROR_EOF;

            Marshal.Copy(temp, 0, (IntPtr)buf, bytesRead);
            return bytesRead;
        }
        catch (Exception ex)
        {
            // Нативные колбэки FFmpeg не должны бросать; Console.Error в GUI-приложении не виден.
            System.Diagnostics.Trace.TraceError($"[AVIO READ] {ex}");
            return ffmpeg.AVERROR_EXTERNAL;
        }
    }

    private static unsafe long SeekNative(void* opaque, long offset, int whence)
    {
        try
        {
            var state = (StreamState)GCHandle.FromIntPtr((IntPtr)opaque).Target!;
            var stream = state.Stream;

            switch (whence)
            {
                case 0:
                    stream.Seek(offset, SeekOrigin.Begin);
                    break;
                case 1:
                    stream.Seek(offset, SeekOrigin.Current);
                    break;
                case 2:
                    stream.Seek(offset, SeekOrigin.End);
                    break;
                case 0x10000:
                    return stream.Length;
                default:
                    return ffmpeg.AVERROR(EINVAL);
            }

            return stream.Position;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceError($"[AVIO SEEK] {ex}");
            return ffmpeg.AVERROR_EXTERNAL;
        }
    }

    public unsafe void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        if (_avioContext != null)
        {
            AVIOContext* ctx = _avioContext;
            ffmpeg.avio_context_free(&ctx);
            _avioContext = null;
        }

        if (_stateHandle.IsAllocated)
            _stateHandle.Free();
    }

    private const int EINVAL = 22;

    private sealed class StreamState
    {
        private byte[] _buffer = Array.Empty<byte>();

        public readonly Stream Stream;

        public StreamState(Stream stream)
        {
            Stream = stream;
        }

        public byte[] GetBuffer(int size)
        {
            if (_buffer.Length < size)
            {
                _buffer = new byte[size];
            }

            return _buffer;
        }
    }
}
