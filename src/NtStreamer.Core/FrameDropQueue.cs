using System.Diagnostics.CodeAnalysis;

namespace NtStreamer.Core;

/// <summary>
/// Очередь кадров между потоком захвата и потоком обработки, которая не копит отставание.
/// При превышении <c>max</c> отбрасывает старые кадры, режа только по ключевым: остаётся
/// не больше <c>min</c> кадров, а если так нельзя - последний GOP. Если и он длиннее
/// <c>max</c>, очередь очищается и ждёт следующий ключевой кадр. Для потоков из одних ключевых
/// кадров (raw, MJPEG, PCM) это просто «оставить <c>min</c> последних».
/// Один писатель, один читатель.
/// </summary>
public sealed class FrameDropQueue<T>
{
    private readonly object _gate = new();
    private readonly Queue<T> _items = new();
    private readonly int _max;
    private readonly int _min;
    private readonly Func<T, bool> _isKey;
    private readonly Action<T> _release;
    private bool _needKey = true;
    private long _dropped;

    /// <param name="release">Освобождение отброшенного кадра; вызывается под блокировкой очереди.</param>
    public FrameDropQueue(int max, int min, Func<T, bool> isKey, Action<T> release)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(max);
        ArgumentOutOfRangeException.ThrowIfNegative(min);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(min, max);
        ArgumentNullException.ThrowIfNull(isKey);
        ArgumentNullException.ThrowIfNull(release);
        _max = max;
        _min = min;
        _isKey = isKey;
        _release = release;
    }

    public int Count
    {
        get { lock (_gate) return _items.Count; }
    }

    public long Dropped => Volatile.Read(ref _dropped);

    /// <returns>Сколько кадров отброшено этим вызовом, включая сам <paramref name="item"/>.</returns>
    public int Enqueue(T item)
    {
        lock (_gate)
        {
            if (_needKey && !_isKey(item))
            {
                Drop(item);
                return 1;
            }

            _needKey = false;
            _items.Enqueue(item);
            var dropped = _items.Count > _max ? Trim() : 0;
            Monitor.Pulse(_gate);
            return dropped;
        }
    }

    /// <summary>
    /// Ждёт кадр. false - только при отмене и пустой очереди.
    /// </summary>
    public bool TryDequeue([MaybeNullWhen(false)] out T item, CancellationToken cancellationToken)
    {
        using var registration = cancellationToken.Register(static state =>
        {
            var queue = (FrameDropQueue<T>)state!;
            lock (queue._gate)
                Monitor.PulseAll(queue._gate);
        }, this);

        lock (_gate)
        {
            while (_items.Count == 0)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    item = default;
                    return false;
                }

                Monitor.Wait(_gate);
            }

            item = _items.Dequeue();
            return true;
        }
    }

    /// <summary>
    /// Отбросить всё, следующий принятый кадр - ключевой (например, после переподключения).
    /// </summary>
    public void Clear()
    {
        lock (_gate)
        {
            while (_items.TryDequeue(out var item))
                Drop(item);
            _needKey = true;
        }
    }

    private int Trim()
    {
        // Режем по самому раннему ключевому кадру, после которого остаётся не больше min;
        // если такого нет - по последнему ключевому (старые GOP уходят целиком).
        var count = _items.Count;
        var cut = -1;
        var lastKey = -1;
        var index = 0;
        foreach (var item in _items)
        {
            if (_isKey(item))
            {
                if (cut < 0 && count - index <= _min)
                    cut = index;
                lastKey = index;
            }
            index++;
        }

        if (cut < 0)
            cut = lastKey > 0 ? lastKey : count;

        for (var i = 0; i < cut; i++)
            Drop(_items.Dequeue());

        if (_items.Count == 0)
            _needKey = true;
        return cut;
    }

    private void Drop(T item)
    {
        _dropped++;
        _release(item);
    }
}
