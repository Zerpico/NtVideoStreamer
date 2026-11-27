namespace NtStreamer.Client.Shared.Servers;

/// <summary>Один неизменяемый сервер - тот, с которого загружено приложение (Web).</summary>
public sealed class FixedServerStore(ServerInfo server) : IServerStore
{
    public bool IsFixed => true;

    public IReadOnlyList<ServerInfo> Load() => [server];

    public void Save(IReadOnlyList<ServerInfo> servers) =>
        throw new NotSupportedException("The server list is fixed.");
}
