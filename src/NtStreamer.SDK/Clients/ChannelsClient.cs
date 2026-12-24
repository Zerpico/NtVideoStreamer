using System.Net;
using NtStreamer.SDK.Models;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.SDK.Clients;

/// <summary>Запросы к API каналов.</summary>
public sealed class ChannelsClient
{
    private readonly ApiHttpClient _api;

    internal ChannelsClient(ApiHttpClient api)
    {
        _api = api;
    }

    public async Task<IReadOnlyList<ChannelInfoResponse>> GetChannelsAsync(CancellationToken ct = default)
    {
        var response = await GetWithFallbackAsync("channels/", ct);
        await _api.EnsureSuccessAsync(response, ct);
        return await _api.ReadOptionalAsync<List<ChannelInfoResponse>>(response, ct) ?? [];
    }

    public async Task<ChannelInfoResponse?> GetChannelAsync(string path, CancellationToken ct = default)
    {
        var response = await GetWithFallbackAsync($"channels/{WebUtility.UrlEncode(path)}", ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;

        await _api.EnsureSuccessAsync(response, ct);
        return await _api.ReadOptionalAsync<ChannelInfoResponse>(response, ct);
    }

    /// <summary>
    /// GET v2 с откатом на v1: 404 на старом сервере означает «такого канала нет», а не «маршрут не найден».
    /// </summary>
    private async Task<HttpResponseMessage> GetWithFallbackAsync(string route, CancellationToken ct)
    {
        var response = await _api.GetAsync($"api/v2/{route}", ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
            response = await _api.GetAsync($"api/v1/{route}", ct);

        return response;
    }

    public async Task<PlaybackOptionsResponse?> GetPlaybackOptionsAsync(string path, CancellationToken ct = default)
    {
        var encoded = WebUtility.UrlEncode(path);
        var response = await _api.GetAsync($"api/v1/channels/{encoded}/playback", ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;

        await _api.EnsureSuccessAsync(response, ct);
        return await _api.ReadOptionalAsync<PlaybackOptionsResponse>(response, ct);
    }

    public async Task<ChannelInfoResponse> AddSourceAsync(SourceConfig request, CancellationToken ct = default)
    {
        var response = await _api.PostJsonAsync("api/v2/channels/", request, ct);
        if (response.StatusCode == HttpStatusCode.NotFound && request is not DeviceSourceConfig)
        {
            if (request is GeneratorSourceConfig generator &&
                (generator.Bitrate is not null || generator.MaxBitrate is not null || generator.Quality is not null))
                throw new HttpRequestException("Битрейт и качество требуют перезапуска сервера с поддержкой API v2.");
            response = await _api.PostJsonAsync("api/v1/channels/", request, ct);
        }

        await _api.EnsureSuccessAsync(response, ct);
        return await _api.ReadAsync<ChannelInfoResponse>(response, ct);
    }

    public async Task<ChannelInfoResponse?> UpdateSourceAsync(string path, SourceConfig request, CancellationToken ct = default)
    {
        var encoded = WebUtility.UrlEncode(path);
        var response = await _api.PutJsonAsync($"api/v2/channels/{encoded}", request, ct);
        if (response.StatusCode == HttpStatusCode.NotFound && request is not DeviceSourceConfig)
        {
            if (request is GeneratorSourceConfig generator &&
                (generator.Bitrate is not null || generator.MaxBitrate is not null || generator.Quality is not null))
                throw new HttpRequestException("Битрейт и качество требуют перезапуска сервера с поддержкой API v2.");
            response = await _api.PutJsonAsync($"api/v1/channels/{encoded}", request, ct);
        }

        // Обычный 404 - уже удалённый канал: вернуть null. Но если ответил только «маршрут не найден v2»,
        // а источник-устройство 404 в ProblemDetails - «устройство не найдено», это не «канал не найден».
        if (response.StatusCode == HttpStatusCode.NotFound
            && (request is not DeviceSourceConfig || response.Content.Headers.ContentType?.MediaType != "application/problem+json"))
            return null;

        await _api.EnsureSuccessAsync(response, ct);
        return await _api.ReadOptionalAsync<ChannelInfoResponse>(response, ct);
    }

    public async Task<bool> EnableChannelAsync(string path, CancellationToken ct = default)
    {
        var encoded = WebUtility.UrlEncode(path);
        var response = await _api.PatchAsync($"api/v1/channels/{encoded}/enable", ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return false;

        await _api.EnsureSuccessAsync(response, ct);
        return true;
    }

    public async Task<bool> DisableChannelAsync(string path, CancellationToken ct = default)
    {
        var encoded = WebUtility.UrlEncode(path);
        var response = await _api.PatchAsync($"api/v1/channels/{encoded}/disable", ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return false;

        await _api.EnsureSuccessAsync(response, ct);
        return true;
    }

    public async Task<bool> RemoveSourceAsync(string path, CancellationToken ct = default)
    {
        var encoded = WebUtility.UrlEncode(path);
        var response = await _api.DeleteAsync($"api/v1/channels/{encoded}", ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return false;

        await _api.EnsureSuccessAsync(response, ct);
        return true;
    }
}
