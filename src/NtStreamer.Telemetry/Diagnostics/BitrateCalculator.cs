using System.Diagnostics;

namespace NtStreamer.Telemetry.Diagnostics;

public class BitrateCalculator
{
    private readonly CircularBuffer<PacketInfo> _buffer;
    private readonly TimeSpan _calculationInterval;
    private double _cachedBitrate;
    private long _lastCalculationTimestamp;

    public BitrateCalculator(int bufferSizeSeconds = 30, int calculationIntervalMs = 1000)
    {
        if (bufferSizeSeconds <= 0)
            throw new ArgumentOutOfRangeException(nameof(bufferSizeSeconds));
        if (calculationIntervalMs <= 0)
            throw new ArgumentOutOfRangeException(nameof(calculationIntervalMs));

        _buffer = new CircularBuffer<PacketInfo>(bufferSizeSeconds * 60);
        _calculationInterval = TimeSpan.FromMilliseconds(calculationIntervalMs);
        _lastCalculationTimestamp = Stopwatch.GetTimestamp();
    }

    public void RecordPacket(long timestampTicks, int bytes, bool isKeyPacket = false)
    {
        var packetInfo = new PacketInfo(timestampTicks, bytes, isKeyPacket);
        _buffer.Add(packetInfo);
    }

    public double GetBitrate()
    {
        var currentTimestamp = Stopwatch.GetTimestamp();
        var elapsed = Stopwatch.GetElapsedTime(_lastCalculationTimestamp);

        if (elapsed < _calculationInterval)
        {
            return _cachedBitrate;
        }

        _lastCalculationTimestamp = currentTimestamp;
        _cachedBitrate = CalculateBitrate();
        return _cachedBitrate;
    }

    private double CalculateBitrate()
    {
        var packets = _buffer.GetSnapshot();
        if (packets.Count < 2)
            return 0;

        var firstPacket = packets[0];
        var lastPacket = packets[packets.Count - 1];

        var timeSpanTicks = lastPacket.TimestampTicks - firstPacket.TimestampTicks;
        if (timeSpanTicks <= 0)
            return 0;

        var timeSpanSeconds = timeSpanTicks / (double)TimeSpan.TicksPerSecond;
        if (timeSpanSeconds < 0.1)
            return 0;

        long totalBytes = 0;
        for (int i = 0; i < packets.Count; i++)
        {
            totalBytes += packets[i].Bytes;
        }

        var bits = totalBytes * 8.0;
        return bits / timeSpanSeconds;
    }

    public void Clear()
    {
        _buffer.Clear();
        _cachedBitrate = 0;
        _lastCalculationTimestamp = Stopwatch.GetTimestamp();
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
