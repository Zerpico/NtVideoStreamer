using NtStreamer.Core.Abstractions.Telemetry;

namespace Rtmp.Tests.TestDoubles;

internal sealed class NullMetricsSink : IMetricsSink
{
    public void Record<T>(T evt) where T : struct, IMetricEvent
    {
    }
}
