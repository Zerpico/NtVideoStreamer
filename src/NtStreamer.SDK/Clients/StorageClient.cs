using System.Net;
using System.Net.Http.Headers;
using NtStreamer.SDK.Models;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.SDK.Clients;

/// <summary>Запросы к API медиахранилища.</summary>
public sealed class StorageClient
{
    // В Blazor WebAssembly BrowserHttpHandler по умолчанию буферизует тело запроса целиком
    // (HttpContent.ReadAsByteArrayAsync) и падает с OutOfMemoryException на больших файлах.
    // Этот флаг включает потоковую передачу через fetch/TransformStream. На остальных
    // платформах ключ просто игнорируется.
    private static readonly HttpRequestOptionsKey<bool> WasmStreamingRequest = new("WebAssemblyEnableStreamingRequest");

    private readonly ApiHttpClient _api;

    internal StorageClient(ApiHttpClient api)
    {
        _api = api;
    }

    /// <summary>
    /// Загрузка файла в медиахранилище: multipart/form-data POST /api/v1/storage/files (поле "file").
    /// Файл читается в память целиком; вызывающий отвечает за ограничение размера.
    /// </summary>
    public async Task<UploadFileResponse> UploadStorageFileAsync(string filename, byte[] content, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(filename);
        ArgumentNullException.ThrowIfNull(content);

        var multipart = new MultipartFormDataContent();
        multipart.Add(new ByteArrayContent(content), "file", filename);

        using var request = new HttpRequestMessage(HttpMethod.Post, "api/v1/storage/files")
        {
            Content = multipart,
        };
        request.Options.Set(WasmStreamingRequest, true);

        var response = await _api.SendAsync(request, ct);
        await _api.EnsureSuccessAsync(response, ct);
        return await _api.ReadAsync<UploadFileResponse>(response, ct);
    }

    /// <summary>
    /// Потоковая загрузка файла в медиахранилище с прогрессом (доля 0..1). Поток читается
    /// по мере отправки, поэтому файл не нужно держать в памяти целиком.
    /// </summary>
    public async Task<UploadFileResponse> UploadStorageFileAsync(
        string filename,
        Stream content,
        long length,
        IProgress<double>? progress = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(filename);
        ArgumentNullException.ThrowIfNull(content);

        var multipart = new MultipartFormDataContent();
        multipart.Add(new ProgressStreamContent(content, length, progress), "file", filename);

        using var request = new HttpRequestMessage(HttpMethod.Post, "api/v1/storage/files")
        {
            Content = multipart,
        };
        request.Options.Set(WasmStreamingRequest, true);

        var response = await _api.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        await _api.EnsureSuccessAsync(response, ct);
        return await _api.ReadAsync<UploadFileResponse>(response, ct);
    }

    public async Task<IReadOnlyList<UploadFileResponse>> GetStorageFilesAsync(CancellationToken ct = default)
    {
        var response = await _api.GetAsync("api/v1/storage/files", ct);
        await _api.EnsureSuccessAsync(response, ct);
        return await _api.ReadOptionalAsync<List<UploadFileResponse>>(response, ct) ?? [];
    }

    /// <summary>
    /// Страница файлов: <c>GET /api/v2/storage/files?limit=&amp;offset=</c>.
    /// Порядок - <c>upload_date DESC</c>, затем <c>id ASC</c>; на старом v1-пике такого
    /// постраничного ответа нет, поэтому возвращается null для отката к полному списку.
    /// </summary>
    public Task<StorageFilePageResponse?> GetStorageFilesPageAsync(
        int limit = StoragePageLimits.Default, int offset = 0,
        CancellationToken ct = default) =>
        GetStorageFilesPageCoreAsync(limit, offset, null, ct);

    /// <summary>Страница файлов, отфильтрованная по строке поиска.</summary>
    public async Task<StorageFilePageResponse?> SearchStorageFilesPageAsync(
        string search, int limit = StoragePageLimits.Default, int offset = 0, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(search);
        return await GetStorageFilesPageCoreAsync(limit, offset, search.Trim(), ct);
    }

    private async Task<StorageFilePageResponse?> GetStorageFilesPageCoreAsync(
        int limit, int offset, string? search, CancellationToken ct)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, StoragePageLimits.Min);
        ArgumentOutOfRangeException.ThrowIfNegative(offset);

        var query = $"api/v2/storage/files?limit={limit}&offset={offset}";
        if (!string.IsNullOrWhiteSpace(search))
            query += $"&search={Uri.EscapeDataString(search)}";
        var response = await _api.GetAsync(query, ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            // Сервер старше v2: постраничного ответа в основном списке API нет - 404.
            return null;
        }

        await _api.EnsureSuccessAsync(response, ct);
        var page = await _api.ReadAsync<StorageFilePageResponse>(response, ct);

        // Some v2 servers paginate but predate search and silently ignore unknown query parameters.
        // The echoed filter distinguishes them so callers can safely fall back to the v1 full list.
        if (search is not null && !string.Equals(page.Search, search, StringComparison.Ordinal))
            return null;
        return page;
    }

    /// <summary>JPEG-превью файла; null, если превью нет (404).</summary>
    public async Task<byte[]?> GetStorageThumbnailAsync(Guid id, CancellationToken ct = default)
    {
        var response = await _api.GetAsync($"api/v1/storage/files/{id}/thumbnail", ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;

        await _api.EnsureSuccessAsync(response, ct);
        return await response.Content.ReadAsByteArrayAsync(ct);
    }

    /// <summary>Проверка доступности файла Range-запросом для скачивания файла целиком.</summary>
    public async Task<bool> CheckStorageFileDownloadAsync(Guid id, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"api/v1/storage/files/{id}/download?inline=true");
        request.Headers.Range = new RangeHeaderValue(0, 0);
        using var response = await _api.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return false;

        await _api.EnsureSuccessAsync(response, ct);
        return true;
    }

    public async Task<UploadFileResponse?> GetStorageFileAsync(Guid id, CancellationToken ct = default)
    {
        var response = await _api.GetAsync($"api/v1/storage/files/{id}", ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;

        await _api.EnsureSuccessAsync(response, ct);
        return await _api.ReadOptionalAsync<UploadFileResponse>(response, ct);
    }

    public async Task<bool> DeleteStorageFileAsync(Guid id, CancellationToken ct = default)
    {
        var response = await _api.DeleteAsync($"api/v1/storage/files/{id}", ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return false;

        await _api.EnsureSuccessAsync(response, ct);
        return true;
    }
}
