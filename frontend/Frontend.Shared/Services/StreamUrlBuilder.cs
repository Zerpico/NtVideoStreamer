using NtStreamer.SDK;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Frontend.Shared.Services;

/// <summary>
/// Собирает абсолютный адрес потока из относительного пути способа воспроизведения
/// (<see cref="PlaybackOptionResponse.Path"/>) и сетевых точек входа сервера
/// (<c>GET /api/v1/server/endpoints</c>).
///
/// Разделение намеренное: <c>/playback</c> отдаёт только пути и ничего не знает о хосте
/// и портах, а сетевая топология живёт в одном месте — здесь склейка происходит на клиенте.
/// Исключение — ws: он всегда строится от адреса API (<see cref="ApiEndpoint"/>).
/// </summary>
public sealed class StreamUrlBuilder
{
    private readonly INtStreamerClient _client;
    private readonly ApiEndpoint _api;

    private ServerEndpointsResponse? _endpoints;
    private readonly SemaphoreSlim _sync = new(1, 1);

    public StreamUrlBuilder(INtStreamerClient client, ApiEndpoint api)
    {
        _client = client;
        _api = api;
    }

    /// <summary>
    /// Абсолютный URL для подключения к способу воспроизведения.
    /// Для ws адрес строится от <see cref="ApiEndpoint"/> (в WASM — origin страницы,
    /// в MAUI — явно настроенный сервер): тот же хост и порт, куда ходит REST.
    /// Для остальных протоколов (rtsp и т.п.) берётся сетевая топология сервера из
    /// <c>/server/endpoints</c>; если она недоступна — возвращается сам путь.
    /// </summary>
    public async Task<string> BuildAbsoluteAsync(PlaybackOptionResponse option, CancellationToken ct = default)
    {
        // WebSocket-путь живёт на HTTP-слушателе API, отдельного адреса у него нет —
        // серверный host сюда не подставляем: за TLS/прокси/контейнером он даёт
        // недостижимый или mixed-content URL.
        if (string.Equals(option.Transport, "ws", StringComparison.OrdinalIgnoreCase))
            return _api.BuildWebSocketUrl(option.Path);

        var endpoints = await GetEndpointsAsync(ct);

        var protocol = endpoints?.Protocols
            .FirstOrDefault(p => string.Equals(p.Name, option.Transport, StringComparison.OrdinalIgnoreCase));

        if (endpoints is null || protocol is null || string.IsNullOrEmpty(endpoints.Host))
            return option.Path;

        var path = option.Path.StartsWith('/') ? option.Path : "/" + option.Path;
        return $"{protocol.Scheme}://{endpoints.Host}:{protocol.Port}{path}";
    }

    /// <summary>Сбросить кеш точек входа (например, после смены портов в настройках).</summary>
    public void Invalidate() => _endpoints = null;

    private async Task<ServerEndpointsResponse?> GetEndpointsAsync(CancellationToken ct)
    {
        if (_endpoints is not null)
            return _endpoints;

        await _sync.WaitAsync(ct);
        try
        {
            if (_endpoints is not null)
                return _endpoints;

            _endpoints = await _client.GetServerEndpointsAsync(ct);
            return _endpoints;
        }
        catch
        {
            return null; // отработает fallback
        }
        finally
        {
            _sync.Release();
        }
    }
}
