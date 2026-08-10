using NtStreamer.Core.Abstractions.Codecs;

namespace NtStreamer.Codec.Muxer;

public sealed class Fmp4MuxerEngineFactory : IFmp4MuxerEngineFactory
{
    private readonly ulong _maxFragmentLengthInMs;

    public Fmp4MuxerEngineFactory(ulong maxFragmentLengthInMs = 300)
    {
        _maxFragmentLengthInMs = maxFragmentLengthInMs;
    }

    public IFmp4MuxerEngine Create(Action<byte[]> onFragmentReady) =>
        new Fmp4MuxerEngine(_maxFragmentLengthInMs, onFragmentReady);
}
