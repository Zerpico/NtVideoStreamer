using System.Net;
using NtStreamer.SDK;

namespace NtStreamer.Client.Shared.Servers;

/// <summary>
/// Сервер из каталога и его клиент API. Клиент создаётся при первом обращении
/// и закрывается вместе с сессией, когда сервер удаляют из списка.
/// </summary>
public sealed class ServerSession : IDisposable
{
    private readonly string _routePrefix;
    private HttpClient? _http;
    private NtStreamerClient? _client;

    internal ServerSession(ServerInfo info, bool isMultiServer)
    {
        Info = info;
        _routePrefix = isMultiServer ? $"s/{Uri.EscapeDataString(info.Id)}" : "";
        Availability = new ServerAvailability(ServerCatalog.NormalizeAddress(info.Address));
    }

    public ServerInfo Info { get; private set; }

    /// <summary>Доступность сервера и фоновая проверка связи.</summary>
    public ServerAvailability Availability { get; }

    public string Id => Info.Id;

    public string Name => Info.Name;

    /// <summary>Адрес без схемы и завершающего слеша - для подписи в меню.</summary>
    public string DisplayAddress => Info.Address.IsDefaultPort
        ? Info.Address.Host + Info.Address.AbsolutePath.TrimEnd('/')
        : Info.Address.Authority + Info.Address.AbsolutePath.TrimEnd('/');

    public NtStreamerClient Client => _client ??= CreateClient();

    /// <summary>
    /// Ссылка на раздел сервера относительно <c>&lt;base href&gt;</c>: <c>channels</c> в Web,
    /// <c>s/{id}/channels</c> в приложениях.
    /// </summary>
    public string Href(string section = ServerRoutes.Overview)
    {
        if (section.Length == 0)
            return _routePrefix.Length == 0 ? "./" : _routePrefix;

        return _routePrefix.Length == 0 ? section : $"{_routePrefix}/{section}";
    }

    public string ChannelHref(string channelPath) =>
        Href($"{ServerRoutes.Channels}/{EscapePath(channelPath)}");

    public void Dispose()
    {
        _client?.Dispose();
        _http?.Dispose();
        _client = null;
        _http = null;
        Availability.Dispose();
    }

    internal void UpdateInfo(ServerInfo info)
    {
        if (Info == info)
            return;

        _client?.Dispose();
        _http?.Dispose();
        _client = null;
        _http = null;
        Info = info;
        Availability.UpdateAddress(ServerCatalog.NormalizeAddress(info.Address));
    }

    private NtStreamerClient CreateClient()
    {
        var address = ServerCatalog.NormalizeAddress(Info.Address);
        var handler = new ServerAvailabilityHandler(Availability)
        {
            InnerHandler = new HttpClientHandler(),
        };
        // По TLS-серверам пробуем HTTP/2 через ALPN, но без TLS и со старыми
        // серверами автоматически откатываемся на HTTP/1.1.
        _http = new HttpClient(handler)
        {
            BaseAddress = address,
            DefaultRequestVersion = HttpVersion.Version20,
            DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrLower
        };
        return new NtStreamerClient(_http, jsonOptions: null);
    }

    private static string EscapePath(string path) =>
        string.Join('/', path.Split('/').Select(Uri.EscapeDataString));
}
