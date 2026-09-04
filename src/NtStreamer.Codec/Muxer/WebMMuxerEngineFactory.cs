using NtStreamer.Core.Abstractions.Codecs;

namespace NtStreamer.Codec.Muxer;

public sealed class WebMMuxerEngineFactory : IWebMMuxerEngineFactory
{
    private readonly long _targetClusterDurationMs;

    public WebMMuxerEngineFactory(long targetClusterDurationMs = 1000)
    {
        _targetClusterDurationMs = targetClusterDurationMs;
    }

    public IWebMMuxerEngine Create(Action<byte[]> onSegmentReady) =>
        new WebMMuxerEngine(_targetClusterDurationMs, onSegmentReady);
}
