using System.Net;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.SDK.Clients;

/// <summary>Запросы к API диагностики и метрик.</summary>
public sealed class MetricsClient
{
    private readonly ApiHttpClient _api;

    internal MetricsClient(ApiHttpClient api)
    {
        _api = api;
    }

    /// <summary>Системные метрики сервера: <c>GET /api/v1/metrics/system</c>.</summary>
    public async Task<SystemMetricsResponse> GetSystemAsync(CancellationToken ct = default)
    {
        var response = await _api.GetAsync("api/v1/metrics/system", ct);
        await _api.EnsureSuccessAsync(response, ct);
        return await _api.ReadAsync<SystemMetricsResponse>(response, ct);
    }

    /// <summary>Сводка метрик по всем каналам: <c>GET /api/v1/metrics/channels</c>.</summary>
    public async Task<ChannelsSummaryResponse> GetChannelsSummaryAsync(CancellationToken ct = default)
    {
        var response = await _api.GetAsync("api/v1/metrics/channels", ct);
        await _api.EnsureSuccessAsync(response, ct);
        return await _api.ReadAsync<ChannelsSummaryResponse>(response, ct);
    }

    /// <summary>
    /// Подробные метрики канала: <c>GET /api/v1/metrics/channels/{path}?includeSubscribers=...</c>.
    /// null - канал не найден.
    /// </summary>
    public async Task<ChannelMetricsResponse?> GetChannelDetailAsync(
        string path, bool includeSubscribers = false, CancellationToken ct = default)
    {
        var encoded = WebUtility.UrlEncode(path);
        var include = includeSubscribers ? "true" : "false";
        var response = await _api.GetAsync(
            $"api/v1/metrics/channels/{encoded}?includeSubscribers={include}", ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;

        await _api.EnsureSuccessAsync(response, ct);
        return await _api.ReadOptionalAsync<ChannelMetricsResponse>(response, ct);
    }
}
