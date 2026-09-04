using NtStreamer.Core.Models;

namespace NtStreamer.Core.Abstractions.Codecs;

public interface IWebMMuxerEngine : IDisposable
{
    void InitializeTrack(MediaTrack track);
    void ProcessPacket(PooledMediaPacket packet);
    void Flush();
}

public interface IWebMMuxerEngineFactory
{
    IWebMMuxerEngine Create(Action<byte[]> onSegmentReady);
}
