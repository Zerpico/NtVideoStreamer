using System.Net;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.SDK.Clients;

/// <summary>Запросы к API устройств захвата.</summary>
public sealed class DevicesClient
{
    private readonly ApiHttpClient _api;

    internal DevicesClient(ApiHttpClient api)
    {
        _api = api;
    }

    /// <summary>Список камер и микрофонов сервера: <c>GET /api/v1/devices</c>.</summary>
    public async Task<IReadOnlyList<CaptureDeviceResponse>> GetDevicesAsync(CancellationToken ct = default)
    {
        var response = await _api.GetAsync("api/v1/devices", ct);
        await _api.EnsureSuccessAsync(response, ct);
        return await _api.ReadOptionalAsync<List<CaptureDeviceResponse>>(response, ct) ?? [];
    }

    /// <summary>Устройство с режимами: <c>GET /api/v1/devices/{id}</c>; null - устройства нет.</summary>
    public async Task<CaptureDeviceDetailsResponse?> GetDeviceAsync(string id, CancellationToken ct = default)
    {
        var response = await _api.GetAsync($"api/v1/devices/{WebUtility.UrlEncode(id)}", ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;

        await _api.EnsureSuccessAsync(response, ct);
        return await _api.ReadOptionalAsync<CaptureDeviceDetailsResponse>(response, ct);
    }

    /// <summary>
    /// Кадр с камеры в JPEG: <c>GET /api/v1/devices/{id}/snapshot</c>; null - устройства нет.
    /// Занятость (409), лимит (429) и таймаут (504) - исключения из ответа сервера.
    /// </summary>
    public async Task<byte[]?> GetDeviceSnapshotAsync(string id, CancellationToken ct = default)
    {
        var response = await _api.GetAsync($"api/v1/devices/{WebUtility.UrlEncode(id)}/snapshot", ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;

        await _api.EnsureSuccessAsync(response, ct);
        return await response.Content.ReadAsByteArrayAsync(ct);
    }
}
