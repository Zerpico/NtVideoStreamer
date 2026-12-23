using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;
using NtStreamer.SDK.Models;
using NtStreamer.SDK.Models.Requests;
using NtStreamer.SDK.Models.Responses;
using NtStreamer.SDK.Realtime;
using NtStreamer.SDK.Serialization;

namespace NtStreamer.SDK;

public class NtStreamerClient : INtStreamerClient, IDisposable
{
    private readonly HttpClient _httpClient;
    private readonly JsonSerializerOptions _jsonOptions;

    public NtStreamerClient(HttpClient httpClient, IOptions<JsonSerializerOptions>? jsonOptions)
    {
        _httpClient = httpClient;
        // Правила (enum-строки и пр.) регистрирует AddNtStreamerClient; фолбэк - на случай
        // ручного создания клиента вне DI.
        _jsonOptions = jsonOptions?.Value ?? NtStreamerJsonOptions.Create();
        Realtime = new RealtimeClient(httpClient.BaseAddress
            ?? throw new InvalidOperationException("HttpClient.BaseAddress is required for realtime."));
    }

    /// <summary>Realtime-соединение этого сервера: REST и события — одна точка входа.</summary>
    public RealtimeClient Realtime { get; }

    public async Task<ServerInfoResponse> GetServerInfoAsync(CancellationToken ct = default)
    {
        var response = await _httpClient.GetAsync("api/v1/server/", ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<ServerInfoResponse>(_jsonOptions, ct)
            ?? throw new InvalidOperationException("Empty response");
    }

    public async Task<ServerEndpointsResponse> GetServerEndpointsAsync(CancellationToken ct = default)
    {
        var response = await _httpClient.GetAsync("api/v1/server/endpoints", ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<ServerEndpointsResponse>(_jsonOptions, ct)
            ?? throw new InvalidOperationException("Empty response");
    }

    public async Task<ServerEndpointsResponse> ChangeServerEndpointsAsync(ServerEndpointsRequest request, CancellationToken ct = default)
    {
        var response = await _httpClient.PostAsJsonAsync("api/v1/server/endpoints", request, _jsonOptions, ct);
        await EnsureSuccessAsync(response, ct);
        return await response.Content.ReadFromJsonAsync<ServerEndpointsResponse>(_jsonOptions, ct)
               ?? throw new InvalidOperationException("Empty response");
    }

    public async Task<IReadOnlyList<ChannelInfoResponse>> GetChannelsAsync(CancellationToken ct = default)
    {
        var response = await GetWithFallbackAsync("channels/", ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<List<ChannelInfoResponse>>(_jsonOptions, ct)
               ?? new List<ChannelInfoResponse>();
    }

    public async Task<ChannelInfoResponse?> GetChannelAsync(string path, CancellationToken ct = default)
    {
        var response = await GetWithFallbackAsync($"channels/{WebUtility.UrlEncode(path)}", ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;

        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<ChannelInfoResponse>(_jsonOptions, ct);
    }

    /// <summary>
    /// GET v2 с откатом на v1: 404 от старого сервера значит «такого маршрута нет», а не «данных нет».
    /// </summary>
    private async Task<HttpResponseMessage> GetWithFallbackAsync(string route, CancellationToken ct)
    {
        var response = await _httpClient.GetAsync($"api/v2/{route}", ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            response = await _httpClient.GetAsync($"api/v1/{route}", ct);
        }

        return response;
    }

    public async Task<PlaybackOptionsResponse?> GetPlaybackOptionsAsync(string path, CancellationToken ct = default)
    {
        var encoded = WebUtility.UrlEncode(path);
        var response = await _httpClient.GetAsync($"api/v1/channels/{encoded}/playback", ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<PlaybackOptionsResponse>(_jsonOptions, ct);
    }

    public async Task<ChannelInfoResponse> AddSourceAsync(SourceConfig request, CancellationToken ct = default)
    {
        var response = await _httpClient.PostAsJsonAsync("api/v2/channels/", request, _jsonOptions, ct);
        if (response.StatusCode == HttpStatusCode.NotFound && request is not DeviceSourceConfig)
        {
            if (request is GeneratorSourceConfig generator &&
                (generator.Bitrate is not null || generator.MaxBitrate is not null || generator.Quality is not null))
                throw new HttpRequestException("Настройки битрейта генератора требуют сервер с поддержкой API v2.");
            response = await _httpClient.PostAsJsonAsync("api/v1/channels/", request, _jsonOptions, ct);
        }

        await EnsureSuccessAsync(response, ct);
        return await response.Content.ReadFromJsonAsync<ChannelInfoResponse>(_jsonOptions, ct)
               ?? throw new InvalidOperationException("Empty response");
    }

    public async Task<ChannelInfoResponse?> UpdateSourceAsync(string path, SourceConfig request, CancellationToken ct = default)
    {
        var encoded = WebUtility.UrlEncode(path);
        var response = await _httpClient.PutAsJsonAsync($"api/v2/channels/{encoded}", request, _jsonOptions, ct);
        if (response.StatusCode == HttpStatusCode.NotFound && request is not DeviceSourceConfig)
        {
            if (request is GeneratorSourceConfig generator &&
                (generator.Bitrate is not null || generator.MaxBitrate is not null || generator.Quality is not null))
                throw new HttpRequestException("Настройки битрейта генератора требуют сервер с поддержкой API v2.");
            response = await _httpClient.PutAsJsonAsync($"api/v1/channels/{encoded}", request, _jsonOptions, ct);
        }

        // Второй 404 - уже настоящий: канала нет. Первый означал только «сервер не знает v2».
        // У источника-устройства 404 с ProblemDetails - «устройство не найдено», пустой - «канала нет».
        if (response.StatusCode == HttpStatusCode.NotFound
            && (request is not DeviceSourceConfig || response.Content.Headers.ContentType?.MediaType != "application/problem+json"))
            return null;

        await EnsureSuccessAsync(response, ct);
        return await response.Content.ReadFromJsonAsync<ChannelInfoResponse>(_jsonOptions, ct);
    }

    /// <summary>
    /// То же, что <c>EnsureSuccessStatusCode</c>, но с причиной, которую сервер сказал телом ответа.
    /// Номера кода мало: 400 на неприемлемое перекодирование выглядел бы как «Response status code
    /// does not indicate success», и пользователь не узнал бы, что серверу не нравится именно его доля.
    /// </summary>
    private async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        ProblemResponse? problem = null;
        try
        {
            problem = await response.Content.ReadFromJsonAsync<ProblemResponse>(_jsonOptions, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            // Тело - не ProblemDetails (прокси вернул HTML, обрыв связи посреди ответа): остаётся номер.
        }

        string reason = problem?.Detail ?? problem?.Title ?? $"{(int)response.StatusCode} {response.StatusCode}";
        throw new NtStreamerApiException(reason, response.StatusCode, problem?.Code);
    }

    public async Task<bool> EnableChannelAsync(string path, CancellationToken ct = default)
    {
        var encoded = WebUtility.UrlEncode(path);
        var response = await _httpClient.PatchAsync($"api/v1/channels/{encoded}/enable", null, ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return false;

        await EnsureSuccessAsync(response, ct);
        return true;
    }

    public async Task<bool> DisableChannelAsync(string path, CancellationToken ct = default)
    {
        var encoded = WebUtility.UrlEncode(path);
        var response = await _httpClient.PatchAsync($"api/v1/channels/{encoded}/disable", null, ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return false;

        await EnsureSuccessAsync(response, ct);
        return true;
    }

    public async Task<bool> RemoveSourceAsync(string path, CancellationToken ct = default)
    {
        var encoded = WebUtility.UrlEncode(path);
        var response = await _httpClient.DeleteAsync($"api/v1/channels/{encoded}", ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return false;

        await EnsureSuccessAsync(response, ct);
        return true;
    }

    public async Task<ServerMetricsResponse> GetServerMetricsAsync(CancellationToken ct = default)
    {
        var response = await _httpClient.GetAsync("api/v1/metrics/", ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<ServerMetricsResponse>(_jsonOptions, ct)
               ?? throw new InvalidOperationException("Empty response");
    }

    public async Task<ChannelMetricsResponse?> GetChannelMetricsAsync(string path, CancellationToken ct = default)
    {
        var encoded = WebUtility.UrlEncode(path);
        var response = await _httpClient.GetAsync($"api/v1/metrics/channels/{encoded}", ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<ChannelMetricsResponse>(_jsonOptions, ct);
    }

    public async Task<SystemMetricsResponse> GetSystemMetricsAsync(CancellationToken ct = default)
    {
        var response = await _httpClient.GetAsync("api/v1/system/metrics", ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<SystemMetricsResponse>(_jsonOptions, ct)
               ?? throw new InvalidOperationException("Empty response");
    }

    public async Task<UploadFileResponse> UploadStorageFileAsync(string filename, byte[] content, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(filename);
        ArgumentNullException.ThrowIfNull(content);

        // multipart/form-data, поле "file" (как ждёт POST /api/v1/storage/files).
        var multipart = new MultipartFormDataContent();
        multipart.Add(new ByteArrayContent(content), "file", filename);

        var request = new HttpRequestMessage(HttpMethod.Post, "api/v1/storage/files")
        {
            Content = multipart,
        };

        var response = await _httpClient.SendAsync(request, ct);
        await EnsureSuccessAsync(response, ct);
        return await response.Content.ReadFromJsonAsync<UploadFileResponse>(_jsonOptions, ct)
               ?? throw new InvalidOperationException("Empty response");
    }

    public async Task<UploadFileResponse> UploadStorageFileAsync(
        string filename,
        Stream content,
        long length,
        IProgress<double>? progress = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(filename);
        ArgumentNullException.ThrowIfNull(content);

        // multipart/form-data, поле "file"; содержимое отдаётся по частям с отчётом о прогрессе.
        var multipart = new MultipartFormDataContent();
        multipart.Add(new ProgressStreamContent(content, length, progress), "file", filename);

        var request = new HttpRequestMessage(HttpMethod.Post, "api/v1/storage/files")
        {
            Content = multipart,
        };

        var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        await EnsureSuccessAsync(response, ct);
        return await response.Content.ReadFromJsonAsync<UploadFileResponse>(_jsonOptions, ct)
               ?? throw new InvalidOperationException("Empty response");
    }

    public async Task<IReadOnlyList<UploadFileResponse>> GetStorageFilesAsync(CancellationToken ct = default)
    {
        var response = await _httpClient.GetAsync("api/v1/storage/files", ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<List<UploadFileResponse>>(_jsonOptions, ct)
               ?? new List<UploadFileResponse>();
    }

    /// <inheritdoc />
    public async Task<StorageFilePageResponse?> GetStorageFilesPageAsync(
        int limit = StoragePageLimits.Default, int offset = 0,
        CancellationToken ct = default)
        => await GetStorageFilesPageCoreAsync(limit, offset, null, ct);

    public async Task<StorageFilePageResponse?> SearchStorageFilesPageAsync(
        string search, int limit = StoragePageLimits.Default, int offset = 0, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(search);
        return await GetStorageFilesPageCoreAsync(limit, offset, search.Trim(), ct);
    }

    private async Task<StorageFilePageResponse?> GetStorageFilesPageCoreAsync(
        int limit, int offset, string? search, CancellationToken ct)
    {
        // Нижняя граница проверяется здесь, верхняя - нет: сервер зажимает её молча, и осмысленного
        // отказа от клиента не требуется - принятое значение приходит в ответе.
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, StoragePageLimits.Min);
        ArgumentOutOfRangeException.ThrowIfNegative(offset);

        var query = $"api/v2/storage/files?limit={limit}&offset={offset}";
        if (!string.IsNullOrWhiteSpace(search))
            query += $"&search={Uri.EscapeDataString(search)}";
        var response = await _httpClient.GetAsync(query, ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            // Сервер старше v2: неподдерживаемая версия и запасной маршрут API оба дают 404. Решение,
            // идти ли в v1-список, принимает вызывающий - здесь только распознаётся сам случай.
            return null;
        }

        response.EnsureSuccessStatusCode();
        var page = await response.Content.ReadFromJsonAsync<StorageFilePageResponse>(_jsonOptions, ct)
                   ?? throw new InvalidOperationException("Empty response");

        // Some v2 servers paginate but predate search and silently ignore unknown query parameters.
        // The echoed filter distinguishes them so callers can safely fall back to the v1 full list.
        if (search is not null && !string.Equals(page.Search, search, StringComparison.Ordinal))
            return null;
        return page;
    }

    /// <inheritdoc />
    public async Task<byte[]?> GetStorageThumbnailAsync(Guid id, CancellationToken ct = default)
    {
        var response = await _httpClient.GetAsync($"api/v1/storage/files/{id}/thumbnail", ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            // Превью нет - это штатный ответ эндпоинта, а не ошибка: файл без видеодорожки.
            return null;
        }

        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsByteArrayAsync(ct);
    }

    public async Task<bool> CheckStorageFileDownloadAsync(Guid id, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"api/v1/storage/files/{id}/download?inline=true");
        request.Headers.Range = new RangeHeaderValue(0, 0);
        using var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return false;
        await EnsureSuccessAsync(response, ct);
        return true;
    }

    public async Task<UploadFileResponse?> GetStorageFileAsync(Guid id, CancellationToken ct = default)
    {
        var response = await _httpClient.GetAsync($"api/v1/storage/files/{id}", ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<UploadFileResponse>(_jsonOptions, ct);
    }

    public async Task<bool> DeleteStorageFileAsync(Guid id, CancellationToken ct = default)
    {
        var response = await _httpClient.DeleteAsync($"api/v1/storage/files/{id}", ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return false;

        await EnsureSuccessAsync(response, ct);
        return true;
    }

    public async Task<IReadOnlyList<CaptureDeviceResponse>> GetDevicesAsync(CancellationToken ct = default)
    {
        var response = await _httpClient.GetAsync("api/v1/devices", ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<List<CaptureDeviceResponse>>(_jsonOptions, ct) ?? [];
    }

    public async Task<CaptureDeviceDetailsResponse?> GetDeviceAsync(string id, CancellationToken ct = default)
    {
        var response = await _httpClient.GetAsync($"api/v1/devices/{WebUtility.UrlEncode(id)}", ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<CaptureDeviceDetailsResponse>(_jsonOptions, ct);
    }

    public async Task<byte[]?> GetDeviceSnapshotAsync(string id, CancellationToken ct = default)
    {
        var response = await _httpClient.GetAsync($"api/v1/devices/{WebUtility.UrlEncode(id)}/snapshot", ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;
        await EnsureSuccessAsync(response, ct);
        return await response.Content.ReadAsByteArrayAsync(ct);
    }

    public void Dispose() => Realtime.Dispose();
}

/// <summary>
/// Те поля ProblemDetails, которые имеет смысл показать. Целый <c>ProblemDetails</c> в SDK не взят:
/// он тянет ссылку на ASP.NET, а нужен только ответ сервера о причине. Публичный: на него ссылается
/// контекст сериализации, а тот публичный.
/// </summary>
public sealed record ProblemResponse(int? Status, string? Title, string? Detail, string? Code);
