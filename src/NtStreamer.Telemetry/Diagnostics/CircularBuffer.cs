namespace NtStreamer.Telemetry.Diagnostics;

public class CircularBuffer<T>
{
    private readonly T[] _buffer;
    private int _head;
    private int _count;
    private readonly object _lock = new();

    public int Capacity => _buffer.Length;
    public int Count
    {
        get
        {
            lock (_lock) return _count;
        }
    }

    public CircularBuffer(int capacity)
    {
        if (capacity <= 0)
            throw new ArgumentOutOfRangeException(nameof(capacity), "Capacity must be positive");
        _buffer = new T[capacity];
    }

    public void Add(T item)
    {
        lock (_lock)
        {
            _buffer[_head] = item;
            _head = (_head + 1) % _buffer.Length;
            if (_count < _buffer.Length)
                _count++;
        }
    }

    public IReadOnlyList<T> GetSnapshot()
    {
        lock (_lock)
        {
            if (_count == 0)
                return Array.Empty<T>();

            var result = new T[_count];
            var startIndex = _count < _buffer.Length ? 0 : _head;

            for (int i = 0; i < _count; i++)
            {
                var index = (startIndex + i) % _buffer.Length;
                result[i] = _buffer[index];
            }

            return result;
        }
    }

    public void Clear()
    {
        lock (_lock)
        {
            _head = 0;
            _count = 0;
            Array.Clear(_buffer);
        }
    }
}
