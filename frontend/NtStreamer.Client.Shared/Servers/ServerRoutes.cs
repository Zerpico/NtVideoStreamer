namespace NtStreamer.Client.Shared.Servers;

/// <summary>Сегменты маршрутов разделов сервера (после <c>/</c> в Web или <c>/s/{id}/</c> в приложениях).</summary>
public static class ServerRoutes
{
    public const string Overview = "";
    public const string Channels = "channels";
    public const string Library = "library";
    public const string Statistics = "statistics";
    public const string Settings = "settings";

    /// <summary>Страница управления серверами (только в приложениях).</summary>
    public const string ServersPage = "servers";
}
