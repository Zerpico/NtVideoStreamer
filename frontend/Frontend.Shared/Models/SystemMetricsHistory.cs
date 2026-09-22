using NtStreamer.Frontend.Shared.Helpers;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Frontend.Shared.Models;

/// <summary>
/// Клиентский буфер истории системных метрик за скользящее окно (по умолчанию ~60с при поллинге).
/// Сервер отдаёт только текущий снимок; историю для графиков копим здесь на каждый тик поллинга.
/// Кольцевое поведение — старые точки за пределами окна отбрасываются.
/// </summary>
public sealed class SystemMetricsHistory
{
    private readonly int _capacity;
    private readonly RingSeries _cpu;
    private readonly RingSeries _memory;
    private readonly RingSeries _netReceived;
    private readonly RingSeries _netSent;

    public SystemMetricsHistory(int capacity = 30)
    {
        _capacity = Math.Max(2, capacity);
        _cpu = new RingSeries(_capacity);
        _memory = new RingSeries(_capacity);
        _netReceived = new RingSeries(_capacity);
        _netSent = new RingSeries(_capacity);
    }

    /// <summary>Добавить точку по серверному снимку. Вызывается на каждый тик поллинга.</summary>
    public void Append(SystemMetricsResponse metrics)
    {
        // Числовой X (epoch мс) — стабильный идентификатор точки во времени.
        var ts = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        _cpu.Add(ts, Math.Round(metrics.Cpu.UsagePercent, 1));
        // Память — в мегабайтах, читаемая величина для оси.
        _memory.Add(ts, Math.Round(metrics.Memory.WorkingSetBytes / 1_000_000.0, 1));

        // Сеть — сумма по всем устройствам, в мегабитах/с (как принято для полосы пропускания).
        double received = 0, sent = 0;
        foreach (var iface in metrics.Network)
        {
            received += iface.ReceivedBytesPerSec;
            sent += iface.SentBytesPerSec;
        }
        _netReceived.Add(ts, FormatHelpers.ToMbps(received * 8));
        _netSent.Add(ts, FormatHelpers.ToMbps(sent * 8));
    }

    public IReadOnlyList<ChartPoint> Cpu() => _cpu.ToPoints("cpu");

    public IReadOnlyList<ChartPoint> Memory() => _memory.ToPoints("memory");

    public IReadOnlyList<ChartPoint> Network() =>
        _netReceived.ToPoints("received").Concat(_netSent.ToPoints("sent")).ToList();

    /// <summary>Кольцевой буфер точек (числовой ts + значение) одной серии.</summary>
    private sealed class RingSeries
    {
        private readonly int _capacity;
        private readonly Queue<(long Ts, double Value)> _points;

        public RingSeries(int capacity)
        {
            _capacity = capacity;
            _points = new Queue<(long, double)>(capacity);
        }

        public void Add(long ts, double value)
        {
            if (_points.Count >= _capacity)
                _points.Dequeue();
            _points.Enqueue((ts, value));
        }

        public IReadOnlyList<ChartPoint> ToPoints(string series)
        {
            var list = new List<ChartPoint>(_points.Count);
            foreach (var (ts, value) in _points)
                list.Add(new ChartPoint
                {
                    Ts = ts,
                    Time = DateTimeOffset.FromUnixTimeMilliseconds(ts).LocalDateTime.ToString("HH:mm:ss"),
                    Value = value,
                    Series = series
                });
            return list;
        }
    }
}
