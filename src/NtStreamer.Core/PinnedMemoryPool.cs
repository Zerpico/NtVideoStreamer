using System.Buffers;
using System.Collections.Generic;
using System.Runtime.ConstrainedExecution;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace NtStreamer.Core;

/// <summary> Владелец закрепленной памяти. Реализует стандартный IMemoryOwner<T> </summary>
public sealed class PinnedMemoryOwner<T> : IMemoryOwner<T>, IDisposable where T : unmanaged
{
    private int _disposed;
    private readonly T[] _array;
    private readonly PinnedMemoryPool<T>? _pool;
    private readonly int _bucketIndex;
    private readonly IntPtr _pointer;

    internal PinnedMemoryOwner(T[] array, PinnedMemoryPool<T>? pool, int bucketIndex)
    {
        _array = array;
        _pool = pool;
        _bucketIndex = bucketIndex;

        unsafe
        {
            ref T firstElement = ref MemoryMarshal.GetArrayDataReference(array);
            _pointer = (IntPtr)Unsafe.AsPointer(ref firstElement);
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;
        _pool?.Return(_array, _bucketIndex);
    }


    public IntPtr Pointer
    {
        get
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
            return _pointer;
        }
    }

    public Memory<T> Memory => _array;

    public Span<T> Span
    {
        get
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
            return _array.AsSpan();
        }
    }

    public int Length => _array.Length;
}

/// <summary>Пул закрепленной памяти (Pinned Object Heap)</summary>
public sealed class PinnedMemoryPool<T> where T : unmanaged
{
    private static readonly int[] BucketSizes =
    {
        64, 128, 256, 512, 1024,       // 1 КБ
        2048, 4096, 8192, 16384, 32768, // 32 КБ
        65536, 131072, 262144, 524288, 1048576, // 1 МБ
        2097152, 4194304, 8388608, 16777216, 33554432, 67108864 // 64 МБ
    };

    private readonly Bucket[] _buckets;

    // Максимум буферов в одной корзине. Если больше - отдаем на уничтожение GC.
    private const long BucketByteBudget = 32L * 1024 * 1024;

    private PinnedMemoryPool()
    {
        _buckets = new Bucket[BucketSizes.Length];
        for (int i = 0; i < _buckets.Length; i++)
        {
            var capacity = (int)Math.Clamp(BucketByteBudget / ((long)BucketSizes[i] * Unsafe.SizeOf<T>()), 4, 64);
            _buckets[i] = new Bucket(capacity);
        }

        Gen2GcCallback.Register(this);
    }

    public static PinnedMemoryPool<T> Shared { get; } = new PinnedMemoryPool<T>();

    /// <summary> Арендовать буфер способный вместить не менее <paramref name="minBufferSize" /> элементов типа T </summary>
    public PinnedMemoryOwner<T> Rent(int minBufferSize)
    {
        if (minBufferSize <= 0)
            throw new ArgumentOutOfRangeException(nameof(minBufferSize));

        int bucketIndex = GetBucketIndex(minBufferSize);

        // Если размер больше максимальной корзины, создаем вне пула (pool = null)
        if (bucketIndex == -1)
        {
            T[] array = GC.AllocateUninitializedArray<T>(minBufferSize, pinned: true);
            return new PinnedMemoryOwner<T>(array, null, -1);
        }

        var arrayFromPool = _buckets[bucketIndex].Rent();
        arrayFromPool ??= GC.AllocateUninitializedArray<T>(BucketSizes[bucketIndex], pinned: true);
        return new PinnedMemoryOwner<T>(arrayFromPool, this, bucketIndex);
    }

    /// <summary>Вернуть буфер в пул</summary>
    internal void Return(T[] array, int bucketIndex)
    {
        if (bucketIndex < 0 || bucketIndex >= _buckets.Length)
            return;

        _buckets[bucketIndex].Return(array);
    }

    private void Trim()
    {
        var info = GC.GetGCMemoryInfo();
        var load = info.HighMemoryLoadThresholdBytes > 0
            ? (double)info.MemoryLoadBytes / info.HighMemoryLoadThresholdBytes
            : 0;
        foreach (var bucket in _buckets)
        {
            bucket.Trim(Environment.TickCount64, load);
        }
    }

    private sealed class Bucket(int capacity)
    {
        private readonly Stack<T[]> _items = new();
        private long _trimTimestampMs;

        public T[]? Rent()
        {
            lock (_items)
            {
                return _items.Count > 0 ? _items.Pop() : null;
            }
        }

        public void Return(T[] array)
        {
            lock (_items)
            {
                if (_items.Count >= capacity)
                    return;

                if (_items.Count == 0)
                    _trimTimestampMs = 0;

                _items.Push(array);
            }
        }

        public void Trim(long nowMs, double load)
        {
            lock (_items)
            {
                if (_items.Count == 0)
                    return;

                var interval = load >= .90 ? 10_000L : 60_000L;
                if (_trimTimestampMs == 0)
                {
                    _trimTimestampMs = nowMs;
                    return;
                }

                if (nowMs - _trimTimestampMs <= interval)
                    return;

                var count = load >= .90 ? capacity : load >= .70 ? 2 : 1;
                while (_items.Count > 0 && count-- > 0)
                {
                    _items.Pop();
                }

                _trimTimestampMs = _items.Count > 0 ? _trimTimestampMs + interval / 4 : 0;
            }
        }
    }

    // Gen2 callback pattern from dotnet/runtime (MIT), as in PooledPinnedBuffer.cs.
    private sealed class Gen2GcCallback : CriticalFinalizerObject
    {
        private readonly WeakReference<PinnedMemoryPool<T>> _target;

        private Gen2GcCallback(PinnedMemoryPool<T> target)
        {
            _target = new WeakReference<PinnedMemoryPool<T>>(target);
        }

        public static void Register(PinnedMemoryPool<T> target) => _ = new Gen2GcCallback(target);

        ~Gen2GcCallback()
        {
            if (!_target.TryGetTarget(out var target))
                return;

            try
            {
                target.Trim();
            }
            catch
            {
                // Keep receiving callbacks if a trimming attempt fails.
            }

            GC.ReRegisterForFinalize(this);
        }
    }

    /// <summary>Поиск корзины подходящего размера</summary>
    private int GetBucketIndex(int size)
    {
        if (size <= 64)
            return 0;

        // Вычисляем ceil(log2(size)) целочисленно.
        // BitOperations.Log2(x - 1) + 1 дает точный потолок логарифма для любых x > 1.
        int log2Ceil = BitOperations.Log2((uint)(size - 1)) + 1;

        // Индекс в массиве, где 0 соответствует 2^6 (64)
        int index = log2Ceil - 6;
        if (index >= BucketSizes.Length)
            return -1;

        return index;
    }
}
