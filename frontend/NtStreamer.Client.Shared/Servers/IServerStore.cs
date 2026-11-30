namespace NtStreamer.Client.Shared.Servers;

/// <summary>Источник списка серверов. Каждый хост регистрирует свою реализацию.</summary>
public interface IServerStore
{
    /// <summary>Список нельзя менять: Web работает только с сервером, с которого загружен.</summary>
    bool IsFixed { get; }

    IReadOnlyList<ServerInfo> Load();

    void Save(IReadOnlyList<ServerInfo> servers);
}
