using System;
using System.Buffers;
using System.Threading;
using NtStreamer.Core.Models;

namespace NtStreamer.Core.Models;

public sealed class PooledMediaPacket : IDisposable
{
    private IMemoryOwner<byte> _memoryOwner;
    private int _actualDataLength;
    private int _referenceCount;
    private readonly object _lock = new();
    private bool _isDisposed;
    private static long _aliveCount;
    public static long AliveCount => Interlocked.Read(ref _aliveCount);

    public CodecType CodecType { get; set; }
    public bool IsKeyPacket { get; set; }
    public int StreamIndex { get; set; }
    public long SequenceNumber { get; set; }
    public TimeSpan Timestamp { get; set; }

    /// <summary>
    /// DTS — время декодирования. При B-кадрах пакеты приходят в порядке декодирования,
    /// и <see cref="Timestamp"/> (PTS) в этом порядке НЕ монотонен. Всё, что считает
    /// длительности сэмплов (fMP4-мьюксер), должно опираться на DTS.
    /// <c>null</c> — источник его не сообщает, тогда считаем DTS == PTS.
    /// </summary>
    public TimeSpan? DecodeTimestamp { get; set; }

    /// <summary>
    /// Длительность сэмпла. Для видео и звука она выводится из разницы соседних DTS, поэтому
    /// поле обычно пустое. А вот для субтитров длительность — это самостоятельные данные:
    /// сколько времени показывать реплику, и вывести её из соседних пакетов нельзя (между
    /// репликами бывают паузы). <c>null</c> — источник её не сообщает.
    /// </summary>
    public TimeSpan? Duration { get; set; }

    public MediaType MediaType => CodecType switch
    {
        CodecType.NONE => MediaType.None,
        >= (CodecType)65536 => MediaType.Audio,
        _ => MediaType.Video
    };

    public Memory<byte> Memory => _memoryOwner.Memory;
    public ReadOnlySpan<byte> Data => _memoryOwner.Memory.Span.Slice(0, _actualDataLength);
    public ReadOnlyMemory<byte> DataMemory => _memoryOwner.Memory.Slice(0, _actualDataLength);
    public int DataLength => _actualDataLength;
    public int AllocatedSize => _memoryOwner.Memory.Length;
    public bool IsDisposed => _isDisposed;

    private PooledMediaPacket(IMemoryOwner<byte> memoryOwner, int dataLength)
    {
        _memoryOwner = memoryOwner;
        _actualDataLength = dataLength;
        _referenceCount = 1;
        Interlocked.Increment(ref _aliveCount);
    }

    public static PooledMediaPacket Create(ReadOnlySpan<byte> data, CodecType codecType, int streamIndex,
        TimeSpan timestamp, bool isKeyPacket = false)
    {
        IMemoryOwner<byte> memoryOwner = MemoryPool<byte>.Shared.Rent(data.Length);
        data.CopyTo(memoryOwner.Memory.Span);
        return new PooledMediaPacket(memoryOwner, data.Length)
        {
            CodecType = codecType, StreamIndex = streamIndex, Timestamp = timestamp, IsKeyPacket = isKeyPacket
        };
    }

    public static PooledMediaPacket Create(ReadOnlySpan<byte> data, CodecType codecType, int streamIndex,
        long timestampTicks, bool isKeyPacket = false)
    {
        return Create(data, codecType, streamIndex, TimeSpan.FromTicks(timestampTicks), isKeyPacket);
    }

    public static PooledMediaPacket CreateEmpty(int capacity, CodecType codecType, int streamIndex)
    {
        IMemoryOwner<byte> memoryOwner = MemoryPool<byte>.Shared.Rent(capacity);
        return new PooledMediaPacket(memoryOwner, 0) { CodecType = codecType, StreamIndex = streamIndex };
    }

    public void AddReference()
    {
        lock (_lock)
        {
            if (_isDisposed)
            {
                throw new ObjectDisposedException(nameof(PooledMediaPacket));
            }

            Interlocked.Increment(ref _referenceCount);
        }
    }

    public void ReleaseReference()
    {
        if (Interlocked.Decrement(ref _referenceCount) <= 0)
        {
            DisposeInternal();
        }
    }

    public int CopyFrom(ReadOnlySpan<byte> data)
    {
        if (_isDisposed)
        {
            throw new ObjectDisposedException(nameof(PooledMediaPacket));
        }

        var bytesToCopy = Math.Min(data.Length, _memoryOwner.Memory.Length);
        data.Slice(0, bytesToCopy).CopyTo(_memoryOwner.Memory.Span);
        _actualDataLength = bytesToCopy;
        return bytesToCopy;
    }

    public Span<byte> GetWritableSpan()
    {
        if (_isDisposed)
        {
            throw new ObjectDisposedException(nameof(PooledMediaPacket));
        }

        return _memoryOwner.Memory.Span;
    }

    public void SetDataLength(int length)
    {
        if (_isDisposed)
        {
            throw new ObjectDisposedException(nameof(PooledMediaPacket));
        }

        _actualDataLength = Math.Min(length, _memoryOwner.Memory.Length);
    }

    private void DisposeInternal()
    {
        if (_isDisposed)
        {
            return;
        }

        _memoryOwner?.Dispose();
        _actualDataLength = 0;
        _isDisposed = true;
        Interlocked.Decrement(ref _aliveCount);
    }

    public void Dispose() { ReleaseReference(); }
    public void ForceDispose() { DisposeInternal(); }
}
