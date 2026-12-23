namespace NtStreamer.SDK.Models.Responses;

public class ServerInfoResponse
{
    public required string Version { get; set; }
    public required string BuildTime { get; set; }
    public required string CommitHash { get; set; }
    public required string CommitBranch { get; set; }

    /// <summary>Сервер работает только на просмотр: изменяющие запросы запрещены.</summary>
    public bool IsDemoMode { get; set; }
}
