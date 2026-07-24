namespace NtStreamer.Telemetry.Diagnostics;

public class BitrateCalculator
{
    private readonly List<PacketInfo> _buffer;
    private readonly object _lock = new();
    private readonly TimeSpan _window;
    private readonly int _minSamples;
    private readonly double _alpha;
    private double _smoothedBitrate;
    private bool _initialized;

    public BitrateCalculator(double windowSeconds = 10, int minSamples = 30, double ewmaAlpha = 0.15)
    {
        if (windowSeconds <= 0)
            throw new ArgumentOutOfRangeException(nameof(windowSeconds));
        if (minSamples <= 0)
            throw new ArgumentOutOfRangeException(nameof(minSamples));
        if (ewmaAlpha <= 0 || ewmaAlpha > 1)
            throw new ArgumentOutOfRangeException(nameof(ewmaAlpha));

        _window = TimeSpan.FromSeconds(windowSeconds);
        _minSamples = minSamples;
        _alpha = ewmaAlpha;
        _buffer = new List<PacketInfo>(1024);
    }

    public void RecordPacket(long timestampTicks, int bytes, bool isKeyPacket = false)
    {
        lock (_lock)
        {
            _buffer.Add(new PacketInfo(timestampTicks, bytes, isKeyPacket));
            TrimOldEntries(timestampTicks);
        }
    }

    public double GetBitrate()
    {
        lock (_lock)
        {
            if (_buffer.Count < _minSamples)
                return _initialized ? _smoothedBitrate : 0;

            TrimOldEntries(_buffer[^1].TimestampTicks);

            if (_buffer.Count < _minSamples)
                return _initialized ? _smoothedBitrate : 0;

            var first = _buffer[0];
            var last = _buffer[^1];
            var timeSpanTicks = last.TimestampTicks - first.TimestampTicks;

            if (timeSpanTicks <= 0)
                return _initialized ? _smoothedBitrate : 0;

            var timeSpanSeconds = timeSpanTicks / (double)TimeSpan.TicksPerSecond;

            long totalBytes = 0;
            foreach (var p in _buffer)
                totalBytes += p.Bytes;

            var rawBitrate = (totalBytes * 8.0) / timeSpanSeconds;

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
        var cutoff = newestTimestampTicks - _window.Ticks;
        var removeCount = 0;

        for (int i = 0; i < _buffer.Count; i++)
        {
            if (_buffer[i].TimestampTicks >= cutoff)
                break;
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
            _smoothedBitrate = 0;
            _initialized = false;
        }
    }
}

public readonly struct PacketInfo
{
    public long TimestampTicks { get; }
    public int Bytes { get; }
    public bool IsKeyPacket { get; }

    public PacketInfo(long timestampTicks, int bytes, bool isKeyPacket)
    {
        TimestampTicks = timestampTicks;
        Bytes = bytes;
        IsKeyPacket = isKeyPacket;
    }
}
