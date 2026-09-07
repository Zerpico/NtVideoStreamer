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
    /// Если сетевые точки входа недоступны, для ws используется origin браузера,
    /// а для остальных протоколов возвращается сам путь — чтобы UI не падал.
    /// </summary>
    public async Task<string> BuildAbsoluteAsync(PlaybackOptionResponse option, CancellationToken ct = default)
    {
        var endpoints = await GetEndpointsAsync(ct);

        var protocol = endpoints?.Protocols
            .FirstOrDefault(p => string.Equals(p.Name, option.Transport, StringComparison.OrdinalIgnoreCase));

        if (endpoints is null || protocol is null || string.IsNullOrEmpty(endpoints.Host))
            return Fallback(option);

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

    private string Fallback(PlaybackOptionResponse option) =>
        string.Equals(option.Transport, "ws", StringComparison.OrdinalIgnoreCase)
            ? _api.BuildWebSocketUrl(option.Path)
            : option.Path;
}
