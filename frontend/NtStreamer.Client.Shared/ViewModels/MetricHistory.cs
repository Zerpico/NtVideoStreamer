namespace NtStreamer.Client.Shared.ViewModels;

/// <summary>
/// История одной метрики за скользящее окно: кольцевой буфер последних значений.
/// </summary>
public sealed class MetricHistory(int capacity)
{
    private readonly double[] _values = new double[capacity];
    private readonly DateTimeOffset[] _timestamps = new DateTimeOffset[capacity];
    private int _start;

    public int Capacity => _values.Length;

    public int Count { get; private set; }

    public double? Last => Count == 0 ? null : this[Count - 1];

    /// <summary>Значение по порядку от старого к новому.</summary>
    public double this[int index] => _values[(_start + index) % _values.Length];

    /// <summary>Время соответствующего значения по порядку от старого к новому.</summary>
    public DateTimeOffset TimestampAt(int index) => _timestamps[(_start + index) % _timestamps.Length];

    public void Add(double value) => Add(value, DateTimeOffset.UtcNow);

    public void Add(double value, DateTimeOffset timestamp)
    {
        if (Count < _values.Length)
        {
            var slot = (_start + Count) % _values.Length;
            _values[slot] = value;
            _timestamps[slot] = timestamp;
            Count++;
        }
        else
        {
            _values[_start] = value;
            _timestamps[_start] = timestamp;
            _start = (_start + 1) % _values.Length;
        }

    }

    public void Clear()
    {
        _start = 0;
        Count = 0;
    }
}
