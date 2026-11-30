namespace NtStreamer.Client.Shared.Servers;

/// <summary>Сохранённый сервер. <see cref="Id"/> стабилен и используется в маршрутах приложений.</summary>
public sealed record ServerInfo(string Id, string Name, Uri Address);
