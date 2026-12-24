using Microsoft.AspNetCore.SignalR.Client;

namespace NtStreamer.SDK.Realtime;

/// <summary>
/// Задержки переподключения хаба: пока подписка жива, попытки не прекращаются.
/// </summary>
public sealed class RealtimeRetryPolicy : IRetryPolicy
{
    private static readonly TimeSpan[] Delays =
    [
        TimeSpan.Zero,
        TimeSpan.FromSeconds(2),
        TimeSpan.FromSeconds(5),
        TimeSpan.FromSeconds(10),
        TimeSpan.FromSeconds(30)
    ];

    public TimeSpan? NextRetryDelay(RetryContext retryContext)
    {
        int index = (int)Math.Min(retryContext.PreviousRetryCount, Delays.Length - 1);
        return Delays[index];
    }
}
