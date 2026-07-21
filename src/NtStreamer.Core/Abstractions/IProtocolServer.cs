namespace NtStreamer.Core.Abstractions;

public interface IProtocolServer
{
    /// <summary> Имя протокола (например "RTSP", "RTMP"). </summary>
    string ProtocolName { get; }

    /// <summary> TCP-порт, который слушает сервер. </summary>
    int Port { get; }

    /// <summary> Запущен ли приём соединений. </summary>
    bool IsRunning { get; }
}