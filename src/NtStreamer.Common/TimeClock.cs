using System.Globalization;

namespace NtStreamer.Common;

public class TimeClock
{
    public TimeClock()
    {
        _create = DateTime.UtcNow;
        _start = DateTime.UtcNow;
    }

    public void Start()
    {
        _start = DateTime.UtcNow;
    }

    public void Update()
    {
        _start = DateTime.UtcNow;
    }

    public long StartToNow()
    {
        return (long)(DateTime.UtcNow - _start).TotalMilliseconds;
    }

    public long CreateToNow()
    {
        return (long)(DateTime.UtcNow - _create).TotalMilliseconds;
    }

    public static long Now()
    {
        return (long)(DateTime.UtcNow - DateTime.UnixEpoch).TotalMilliseconds;
    }

    public static long NowMicro()
    {
        return (long)(DateTime.UtcNow - DateTime.UnixEpoch).TotalMicroseconds;
    }

    public static string GetFmtTime(string format, DateTime? time = null)
    {
        var targetTime = time ?? DateTime.Now;
        return targetTime.ToString(format, CultureInfo.InvariantCulture);
    }

    private readonly DateTime _create;
    private DateTime _start;
}

// Extension for microseconds
public static class DateTimeExtensions
{
    public static double TotalMicroseconds(this TimeSpan timeSpan)
    {
        return timeSpan.Ticks / 10.0; // 1 tick = 100 nanoseconds, 1 microsecond = 1000 nanoseconds
    }
}