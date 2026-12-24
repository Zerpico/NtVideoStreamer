using NtStreamer.SDK.Models.Requests;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.SDK.Clients;

/// <summary>Запросы к API информации о сервере и его адресах.</summary>
public sealed class ServerClient
{
    private readonly ApiHttpClient _api;

    internal ServerClient(ApiHttpClient api)
    {
        _api = api;
    }

    public async Task<ServerInfoResponse> GetServerInfoAsync(CancellationToken ct = default)
    {
        var response = await _api.GetAsync("api/v1/server/", ct);
        await _api.EnsureSuccessAsync(response, ct);
        return await _api.ReadAsync<ServerInfoResponse>(response, ct);
    }

    /// <summary>
    /// Адреса и порты входа в сервер (host + протоколы/порты); нужны, чтобы собрать полный
    /// адрес потока для стороннего или ручного воспроизведения.
    /// </summary>
    public async Task<ServerEndpointsResponse> GetServerEndpointsAsync(CancellationToken ct = default)
    {
        var response = await _api.GetAsync("api/v1/server/endpoints", ct);
        await _api.EnsureSuccessAsync(response, ct);
        return await _api.ReadAsync<ServerEndpointsResponse>(response, ct);
    }

    public async Task<ServerEndpointsResponse> ChangeServerEndpointsAsync(
        ServerEndpointsRequest request, CancellationToken ct = default)
    {
        var response = await _api.PostJsonAsync("api/v1/server/endpoints", request, ct);
        await _api.EnsureSuccessAsync(response, ct);
        return await _api.ReadAsync<ServerEndpointsResponse>(response, ct);
    }
}
