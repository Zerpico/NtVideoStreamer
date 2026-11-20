using NtStreamer.SDK.Realtime;

namespace NtStreamer.Http.Realtime;

internal static class MetricsSubscriptionPolicy
{
    public static TimeSpan ResolveInterval(TimeSpan? requested, TimeSpan defaultInterval)
    {
        if (defaultInterval < MetricsRealtimeLimits.MinimumInterval
            || defaultInterval > MetricsRealtimeLimits.MaximumInterval)
        {
            throw new InvalidOperationException(
                $"Configured metrics interval must be between {MetricsRealtimeLimits.MinimumInterval} and {MetricsRealtimeLimits.MaximumInterval}.");
        }

        TimeSpan interval = requested ?? defaultInterval;
        if (interval < MetricsRealtimeLimits.MinimumInterval
            || interval > MetricsRealtimeLimits.MaximumInterval)
        {
            throw new ArgumentOutOfRangeException(
                nameof(requested), interval,
                $"Interval must be between {MetricsRealtimeLimits.MinimumInterval} and {MetricsRealtimeLimits.MaximumInterval}.");
        }

        return interval;
    }
}
