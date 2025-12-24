namespace NtStreamer.Http.Responses;

public class ServerInfo
{
    /// <summary> Версия сервера </summary>
    public required string Version { get; set; }
    public required string BuildTime { get; set; }
}
