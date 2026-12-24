using System.Security.Cryptography;
using System.Text;

namespace NtStreamer.Http.Realtime;

internal readonly record struct MetricsSubscriptionKey(
    string? ChannelPath,
    TimeSpan Interval,
    bool IncludeSubscribers)
{
    public string GroupName
    {
        get
        {
            string value = $"{ChannelPath ?? string.Empty}\n{Interval.Ticks}\n{IncludeSubscribers}";
            return $"metrics:{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)))}";
        }
    }
}
