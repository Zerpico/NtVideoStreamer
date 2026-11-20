namespace NtStreamer.Client.Core.Models.Metrics;

/// <summary>Кольцевой буфер точек (числовой ts + значение) одной серии графиков.</summary>
/// <remarks>
/// Точки с неувеличивающимся временем отбрасываются: два снимка могут попасть в одну
/// миллисекунду, а дубли X дают лишние строки в подсказке и тратят окно.
/// </remarks>
internal sealed class RingSeries
{
    private readonly int _capacity;
    private readonly Queue<(long Ts, double Value)> _points;
    private long _lastTs = long.MinValue;

    public RingSeries(int capacity)
    {
        _capacity = capacity;
        _points = new Queue<(long, double)>(capacity);
    }

    public void Add(long ts, double value)
    {
        if (ts <= _lastTs)
            return;

        _lastTs = ts;

        if (_points.Count >= _capacity)
            _points.Dequeue();

        _points.Enqueue((ts, value));
    }

    public void Clear()
    {
        _points.Clear();
        _lastTs = long.MinValue;
    }

    public IReadOnlyList<ChartPoint> ToPoints(string series)
    {
        var list = new List<ChartPoint>(_points.Count);
        foreach (var (ts, value) in _points)
        {
            list.Add(new ChartPoint
            {
                Ts = ts,
                Value = value,
                Series = series
            });
        }

        return list;
    }
}
