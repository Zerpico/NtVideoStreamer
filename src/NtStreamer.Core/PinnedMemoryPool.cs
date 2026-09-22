using System.Buffers;
using System.Collections.Concurrent;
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
        _pool?.Return(this, _bucketIndex);
    }

    /// <summary> Внутренний метод для оживления объекта при повторном использовании из пула </summary>
    internal void Revive() => Volatile.Write(ref _disposed, 0);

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

/// <summary> Пул закрепленной памяти (использует Pinned Object Heap) </summary>
public sealed class PinnedMemoryPool<T> where T : unmanaged
{
    private static readonly int[] BucketSizes =
    {
        64, 128, 256, 512, 1024,       // 1 КБ
        2048, 4096, 8192, 16384, 32768, // 32 КБ
        65536, 131072, 262144, 524288, 1048576, // 1 МБ
        2097152, 4194304, 8388608, 16777216, 33554432, 67108864 // 64 МБ
    };

    private readonly ConcurrentQueue<PinnedMemoryOwner<T>>[] _buckets;

    // Максимум буферов в одной корзине. Если больше - отдаем на уничтожение GC.
    private const int MaxArraysPerBucket = 16;

    private PinnedMemoryPool()
    {
        _buckets = new ConcurrentQueue<PinnedMemoryOwner<T>>[BucketSizes.Length];
        for (int i = 0; i < _buckets.Length; i++)
        {
            _buckets[i] = new ConcurrentQueue<PinnedMemoryOwner<T>>();
        }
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

        var queue = _buckets[bucketIndex];
        if (queue.TryDequeue(out var owner))
        {
            owner.Revive();
            return owner;
        }

        // Выделяем новый массив размером ровно с размер корзины
        T[] newArray = GC.AllocateUninitializedArray<T>(BucketSizes[bucketIndex], pinned: true);
        return new PinnedMemoryOwner<T>(newArray, this, bucketIndex);
    }

    /// <summary> Внутренний метод для возврата буфера в пул </summary>
    internal void Return(PinnedMemoryOwner<T> owner, int bucketIndex)
    {
        if (bucketIndex < 0 || bucketIndex >= _buckets.Length)
            return;

        var queue = _buckets[bucketIndex];

        if (queue.Count < MaxArraysPerBucket)
        {
            queue.Enqueue(owner);
            return;
        }
        // Если пул переполнен, просто забываем ссылку GC сам почистит
    }

    /// <summary> Поиск корзины необходимого размера за O(1) </summary>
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