using NtStreamer.Core.Models;

namespace NtStreamer.Core.Abstractions;

public interface IFmp4MuxerEngine : IDisposable
{
    void InitializeTrack(MediaTrack track);
    void ProcessPacket(PooledMediaPacket packet);
    void Flush();
}

public interface IFmp4MuxerEngineFactory
{
    IFmp4MuxerEngine Create(Action<byte[]> onFragmentReady);
}
