using System.Buffers;
using System.Net;
using System.Net.Http.Headers;
using NtStreamer.SDK.Models;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.SDK.Clients;

/// <summary>Запросы к API медиахранилища.</summary>
public sealed class StorageClient
{
    private const double MinProgressDelta = 0.01;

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

        // В браузере fetch с потоковым телом запроса работает только поверх HTTP/2/3,
        // а сервер по умолчанию слушает обычный HTTP/1.1 (ERR_ALPN_NEGOTIATION_FAILED).
        // Поэтому WASM-клиент режет файл на куски и отправляет их обычными запросами.
        if (OperatingSystem.IsBrowser())
            return await UploadStorageFileChunkedAsync(filename, content, length, progress, ct).ConfigureAwait(false);

        var multipart = new MultipartFormDataContent();
        multipart.Add(new ProgressStreamContent(content, length, progress), "file", filename);

        using var request = new HttpRequestMessage(HttpMethod.Post, "api/v1/storage/files")
        {
            Content = multipart,
        };

        var response = await _api.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        await _api.EnsureSuccessAsync(response, ct);
        return await _api.ReadAsync<UploadFileResponse>(response, ct);
    }

    private async Task<UploadFileResponse> UploadStorageFileChunkedAsync(
        string filename,
        Stream content,
        long length,
        IProgress<double>? progress,
        CancellationToken ct)
    {
        Guid? uploadId = null;
        var buffer = ArrayPool<byte>.Shared.Rent(StorageUploadLimits.ChunkSize);
        try
        {
            using var initRequest = new HttpRequestMessage(
                HttpMethod.Post,
                $"api/v1/storage/files/uploads?filename={Uri.EscapeDataString(filename)}");
            using var initResponse = await _api.SendAsync(initRequest, ct);
            await _api.EnsureSuccessAsync(initResponse, ct);
            var session = await _api.ReadAsync<UploadSessionResponse>(initResponse, ct);
            uploadId = session.UploadId;

            long total = 0;
            var lastReported = -1d;
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                var read = await ReadChunkAsync(content, buffer, StorageUploadLimits.ChunkSize, ct).ConfigureAwait(false);
                if (read == 0)
                    break;

                using var chunkContent = new ByteArrayContent(buffer, 0, read);
                chunkContent.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
                using var chunkRequest = new HttpRequestMessage(
                    HttpMethod.Post,
                    $"api/v1/storage/files/uploads/{session.UploadId}/chunks?offset={total}")
                {
                    Content = chunkContent,
                };
                using var chunkResponse = await _api.SendAsync(chunkRequest, ct);
                await _api.EnsureSuccessAsync(chunkResponse, ct);

                total += read;
                if (length > 0)
                {
                    var fraction = Math.Clamp((double)total / length, 0d, 1d);
                    if (lastReported < 0 || fraction - lastReported >= MinProgressDelta || fraction >= 1d)
                    {
                        lastReported = fraction;
                        progress?.Report(fraction);
                    }
                }

                if (read < StorageUploadLimits.ChunkSize)
                    break;
            }

            if (length == 0)
                progress?.Report(1d);

            using var completeRequest = new HttpRequestMessage(
                HttpMethod.Post,
                $"api/v1/storage/files/uploads/{session.UploadId}/complete");
            using var completeResponse = await _api.SendAsync(
                completeRequest, HttpCompletionOption.ResponseHeadersRead, ct);
            await _api.EnsureSuccessAsync(completeResponse, ct);
            uploadId = null;
            return await _api.ReadAsync<UploadFileResponse>(completeResponse, ct);
        }
        catch
        {
            if (uploadId is { } id)
                await TryCancelChunkedUploadAsync(id).ConfigureAwait(false);
            throw;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static async Task<int> ReadChunkAsync(Stream source, byte[] buffer, int size, CancellationToken ct)
    {
        var total = 0;
        while (total < size)
        {
            var read = await source.ReadAsync(buffer.AsMemory(total, size - total), ct).ConfigureAwait(false);
            if (read == 0)
                break;
            total += read;
        }
        return total;
    }

    private async Task TryCancelChunkedUploadAsync(Guid uploadId)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            using var request = new HttpRequestMessage(
                HttpMethod.Delete,
                $"api/v1/storage/files/uploads/{uploadId}");
            using var response = await _api.SendAsync(request, timeout.Token).ConfigureAwait(false);
        }
        catch
        {
            // Отмена сессии - best effort; сервер всё равно подчистит устаревшие временные файлы.
        }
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
