namespace NtStreamer.Client.Shared.ViewModels;

/// <summary>
/// История одной метрики за скользящее окно: кольцевой буфер последних значений.
/// <see cref="Version"/> растёт с каждым добавлением - по нему график понимает, что пора перестроиться.
/// </summary>
public sealed class MetricHistory(int capacity)
{
    private readonly double[] _values = new double[capacity];
    private int _start;

    public int Capacity => _values.Length;

    public int Count { get; private set; }

    public int Version { get; private set; }

    public double? Last => Count == 0 ? null : this[Count - 1];

    public double Max
    {
        get
        {
            var max = 0d;
            for (var i = 0; i < Count; i++)
                max = Math.Max(max, this[i]);
            return max;
        }
    }

    /// <summary>Значение по порядку от старого к новому.</summary>
    public double this[int index] => _values[(_start + index) % _values.Length];

    public void Add(double value)
    {
        if (Count < _values.Length)
        {
            _values[(_start + Count) % _values.Length] = value;
            Count++;
        }
        else
        {
            _values[_start] = value;
            _start = (_start + 1) % _values.Length;
        }

        Version++;
    }

    public void Clear()
    {
        _start = 0;
        Count = 0;
        Version++;
    }
}
