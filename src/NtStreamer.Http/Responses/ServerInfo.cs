namespace NtStreamer.Http.Responses;

public class ServerInfo
{
    /// <summary> Версия сервера </summary>
    public required string Version { get; set; }
    /// <summary> Время сборки </summary>
    public required string BuildTime { get; set; }
    /// <summary> Hash коммита </summary>
    public required string CommitHash { get; set; }
/// <summary> Branch коммита </summary>
    public required string CommitBranch { get; set; }
}
