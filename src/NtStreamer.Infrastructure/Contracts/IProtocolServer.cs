namespace NtStreamer.Infrastructure.Contracts;

public interface IProtocolServer
{
    string ProtocolName { get; }
    int Port { get; }
    bool IsRunning { get; }
}
