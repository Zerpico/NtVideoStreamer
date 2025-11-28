using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System;
using System.Threading;


namespace NtStreamer.Common.Queue;

public class ReaderWriterQueue<T> where T : class
{
    private const int DEFAULT_CAPACITY = 32;

    private struct Slot
    {
        public T Value;
        public bool HasValue;
    }

    private readonly Slot[] _buffer;
    private readonly int _capacity;
    private readonly int _mask;

    private volatile int _head;
    private volatile int _tail;

    public ReaderWriterQueue(int capacity = DEFAULT_CAPACITY)
    {
        // Round up to power of two
        capacity = CeilToPow2(Math.Max(2, capacity));

        _buffer = new Slot[capacity];
        _capacity = capacity;
        _mask = capacity - 1;
        _head = 0;
        _tail = 0;
    }

    public bool TryEnqueue(T item)
    {
        int currentTail = _tail;
        int currentHead = _head;

        // Check if queue is full
        if (currentTail - currentHead >= _capacity)
            return false;

        int index = currentTail & _mask;

        // Use Interlocked to ensure thread safety for producer
        if (Interlocked.CompareExchange(ref _tail, currentTail + 1, currentTail) == currentTail)
        {
            Volatile.Write( ref _buffer[index].Value, item);
            Volatile.Write(ref _buffer[index].HasValue, true);
            return true;
        }

        return false;
    }

    public bool TryDequeue(out T result)
    {
        int currentHead = _head;
        int currentTail = _tail;

        // Check if queue is empty
        if (currentHead >= currentTail)
        {
            result = default;
            return false;
        }

        int index = currentHead & _mask;

        // Check if slot has value (producer might still be writing)
        if (!Volatile.Read(ref _buffer[index].HasValue))
        {
            result = default;
            return false;
        }

        result = Volatile.Read(ref _buffer[index].Value);
        Volatile.Write(ref _buffer[index].HasValue, false);

        Interlocked.Exchange(ref _head, currentHead + 1);
        return true;
    }

    public int Count
    {
        get
        {
            int head = Volatile.Read(ref _head);
            int tail = Volatile.Read(ref _tail);
            return Math.Max(0, tail - head);
        }
    }

    private static int CeilToPow2(int x)
    {
        x--;
        x |= x >> 1;
        x |= x >> 2;
        x |= x >> 4;
        x |= x >> 8;
        x |= x >> 16;
        return x + 1;
    }
}

public class BlockingReaderWriterQueue<T> where T : class
{
    private readonly ReaderWriterQueue<T> _innerQueue;
    private readonly SemaphoreSlim _semaphore;

    public BlockingReaderWriterQueue(int capacity = 32)
    {
        _innerQueue = new ReaderWriterQueue<T>(capacity);
        _semaphore = new SemaphoreSlim(0);
    }

    public bool TryEnqueue(T item)
    {
        if (_innerQueue.TryEnqueue(item))
        {
            _semaphore.Release();
            return true;
        }
        return false;
    }

    public void Enqueue(T item)
    {
        while (!TryEnqueue(item))
        {
            Thread.Yield();
        }
    }

    public bool TryDequeue(out T result)
    {
        if (_innerQueue.TryDequeue(out result))
        {
            return true;
        }
        return false;
    }

    public T Dequeue()
    {
        _semaphore.Wait();
        T result = default;
        while (!_innerQueue.TryDequeue(out result))
        {
            Thread.Yield();
        }
        return result;
    }

    public bool TryDequeue(TimeSpan timeout, out T result)
    {
        if (_semaphore.Wait(timeout))
        {
            while (!_innerQueue.TryDequeue(out result))
            {
                Thread.Yield();
            }
            return true;
        }

        result = default;
        return false;
    }

    public int Count => _innerQueue.Count;
}