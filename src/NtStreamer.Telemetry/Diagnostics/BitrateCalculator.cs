using System.Diagnostics;

namespace NtStreamer.Telemetry.Diagnostics;

/// <summary>
/// Скользящий расчёт битрейта по окну реального времени. Хранит пакеты (время + размер) за
/// последние <c>windowSeconds</c> и на каждый запрос считает: <c>сумма_байт * 8 / прошедшее_время</c>.
///
/// <para><b>Знаменатель — фактически прошедшее время</b> (<c>now − первый пакет в окне</c>), а не
/// «последний минус первый»: так значение корректно и на старте (когда окно ещё не заполнено), и
/// после прогрева. От стартового всплеска (пачка пакетов из GOP-кэша за доли секунды) защищает
/// минимальный знаменатель <see cref="MinElapsedFraction"/> от окна — делить на микроинтервал нельзя.</para>
///
/// <para>Поверх оконного среднего — лёгкий EWMA, чтобы убрать дёрганье между запросами.</para>
///
    /// <para>Шкало-агностичен: и окно, и timestamp'ы — в одной единице (тиках), задаваемой
    /// <paramref name="ticksPerSecond"/>. Текущее время передаётся снаружи в
    /// <see cref="GetBitrate(long)"/>, чтобы совпадать со шкалой <see cref="RecordPacket"/> и
    /// быть тестируемым.</para>
    /// </summary>
public class BitrateCalculator
{
    /// <summary>Минимальная доля окна, на которую делим на старте — защита от деления на микроинтервал.</summary>
    private const double MinElapsedFraction = 0.1;

    private readonly List<PacketInfo> _buffer;
    private readonly object _lock = new();
    private readonly long _windowTicks;
    private readonly long _minElapsedTicks;
    private readonly double _ticksPerSecond;
    private readonly double _alpha;

    private long _windowBytes;
    private double _smoothedBitrate;
    private bool _initialized;

    /// <param name="ticksPerSecond">
    /// Частота тиков шкалы, в которой приходят timestamp'ы (<see cref="Stopwatch.Frequency"/> для
    /// монотонного таймера). И окно, и битрейт считаются в этой единице.
    /// </param>
    public BitrateCalculator(double windowSeconds = 10, double ewmaAlpha = 0.3,
        double ticksPerSecond = TimeSpan.TicksPerSecond)
    {
        if (windowSeconds <= 0)
            throw new ArgumentOutOfRangeException(nameof(windowSeconds));
        if (ewmaAlpha <= 0 || ewmaAlpha > 1)
            throw new ArgumentOutOfRangeException(nameof(ewmaAlpha));
        if (ticksPerSecond <= 0)
            throw new ArgumentOutOfRangeException(nameof(ticksPerSecond));

        _ticksPerSecond = ticksPerSecond;
        _windowTicks = (long)(windowSeconds * ticksPerSecond);
        _minElapsedTicks = Math.Max(1, (long)(_windowTicks * MinElapsedFraction));
        _alpha = ewmaAlpha;
        _buffer = new List<PacketInfo>(1024);
    }

    public void RecordPacket(long timestampTicks, int bytes)
    {
        lock (_lock)
        {
            _buffer.Add(new PacketInfo(timestampTicks, bytes));
            _windowBytes += bytes;
            TrimOldEntries(timestampTicks);
        }
    }

    /// <summary>Текущий битрейт. Удобная перегрузка: берёт «сейчас» из монотонного таймера.</summary>
    public double GetBitrate() => GetBitrate(Stopwatch.GetTimestamp());

    /// <param name="nowTicks">Текущий момент в той же шкале, что и timestamp'ы пакетов.</param>
    public double GetBitrate(long nowTicks)
    {
        lock (_lock)
        {
            var now = nowTicks;
            TrimOldEntries(now);

            if (_buffer.Count == 0)
                return 0;

            // Знаменатель — прошедшее время от первого пакета в окне до текущего момента,
            // но не меньше защитного минимума (иначе burst на старте даст ложный всплеск).
            var elapsedTicks = now - _buffer[0].TimestampTicks;
            if (elapsedTicks < _minElapsedTicks)
                elapsedTicks = _minElapsedTicks;

            var elapsedSeconds = elapsedTicks / _ticksPerSecond;
            var rawBitrate = (_windowBytes * 8.0) / elapsedSeconds;

            if (!_initialized)
            {
                _initialized = true;
                _smoothedBitrate = rawBitrate;
            }
            else
            {
                _smoothedBitrate = _alpha * rawBitrate + (1.0 - _alpha) * _smoothedBitrate;
            }

            return _smoothedBitrate;
        }
    }

    private void TrimOldEntries(long newestTimestampTicks)
    {
        var cutoff = newestTimestampTicks - _windowTicks;
        var removeCount = 0;

        for (int i = 0; i < _buffer.Count; i++)
        {
            if (_buffer[i].TimestampTicks >= cutoff)
                break;
            _windowBytes -= _buffer[i].Bytes;
            removeCount++;
        }

        if (removeCount > 0)
            _buffer.RemoveRange(0, removeCount);
    }

    public void Clear()
    {
        lock (_lock)
        {
            _buffer.Clear();
            _windowBytes = 0;
            _smoothedBitrate = 0;
            _initialized = false;
        }
    }
}

public readonly struct PacketInfo
{
    public long TimestampTicks { get; }
    public int Bytes { get; }

    public PacketInfo(long timestampTicks, int bytes)
    {
        TimestampTicks = timestampTicks;
        Bytes = bytes;
    }
}
