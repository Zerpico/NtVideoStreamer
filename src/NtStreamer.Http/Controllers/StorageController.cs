using Asp.Versioning.Builder;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;
using NtStreamer.Core.Abstractions.Codecs;
using NtStreamer.Core.Configuration;
using NtStreamer.Http.Errors;
using NtStreamer.Http.Mappers;
using NtStreamer.Http.Services;
using NtStreamer.Infrastructure.Contracts;
using NtStreamer.Infrastructure.Models;
using NtStreamer.SDK.Models;
using NtStreamer.SDK.Models.Responses;
using NtStreamer.SDK.Problems;
using System.Buffers;

namespace NtStreamer.Http.Controllers;

internal static class StorageEndpoint
{
    // Границы страницы объявлены в SDK (StoragePageLimits): это контракт для клиента, а не деталь
    // сервера, и держать его в двух местах - значит рано или поздно разойтись.

    internal static IEndpointRouteBuilder MapStorage(this IEndpointRouteBuilder builder, ApiVersionSet versionSet)
    {
        var storageV1 = builder
           .MapGroup("/api/v{version:apiVersion}/storage")
           .WithTags("Storage")
           .WithApiVersionSet(versionSet)
           .MapToApiVersion(1);

        storageV1.MapPost("/files", UploadFile)
            .DisableAntiforgery()
            .WithFormOptions(multipartBodyLengthLimit: long.MaxValue)
            .Produces<UploadFileResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status415UnsupportedMediaType)
            .ProducesProblem(StatusCodes.Status500InternalServerError)
            .AllowAnonymous();

        storageV1.MapGet("/files", GetAllFiles)
            .Produces<IReadOnlyList<UploadFileResponse>>();
        storageV1.MapGet("/files/{id}", GetFileInfo)
            .Produces<UploadFileResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);
        storageV1.MapGet("/files/{id}/download", DownloadFile)
            .Produces(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status404NotFound);
        storageV1.MapGet("/files/{id}/thumbnail", GetThumbnail)
            .Produces(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status404NotFound);
        storageV1.MapDelete("/files/{id}", DeleteFile)
            .Produces(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status404NotFound);

        // Пошаговая загрузка для браузера: он не умеет отправлять тело запроса потоком
        // по HTTP/1.1, поэтому файл режется на куски и собирается во временный файл.
        storageV1.MapPost("/files/uploads", InitUpload)
            .DisableAntiforgery()
            .Produces<UploadSessionResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest);
        storageV1.MapPost("/files/uploads/{uploadId:guid}/chunks", AppendUploadChunk)
            .DisableAntiforgery()
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge);
        storageV1.MapPost("/files/uploads/{uploadId:guid}/complete", CompleteUpload)
            .DisableAntiforgery()
            .Produces<UploadFileResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status415UnsupportedMediaType)
            .ProducesProblem(StatusCodes.Status500InternalServerError);
        storageV1.MapDelete("/files/uploads/{uploadId:guid}", CancelUpload)
            .Produces(StatusCodes.Status204NoContent);

        // v2 выросла ровно из одного места: полный список файлов (>1000 записей) мастер тянул целиком
        // и держал в памяти. Остальные маршруты хранилища в v2 не дублируются - загрузка, скачивание,
        // информация о файле и превью работают так же, как работали, поэтому старые клиенты не замечают
        // разницы, а новые получают 404 на v2 и сами деградируют до v1-списка.
        //
        // Именно 404, а не 400: библиотека версионирования с 6.0 выдавливает неподдерживаемую версию
        // из графа маршрутов, и дальше ASP.NET Core отвечает 404 как по неизвестному пути. На клиенте
        // это различие важно - он по 404 понимает, что сервер просто старее, а не что файла нет.
        var storageV2 = builder
           .MapGroup("/api/v{version:apiVersion}/storage")
           .WithTags("Storage")
           .WithApiVersionSet(versionSet)
           .MapToApiVersion(2);

        storageV2.MapGet("/files", GetFilesPage)
            .WithName("GetStorageFilesPage")
            .Produces<StorageFilePageResponse>()
            .ProducesProblem(StatusCodes.Status500InternalServerError);

        return builder;
    }

    private static async Task<IResult> GetAllFiles(
        IFileStorageRepository storage, ILoggerFactory loggerFactory, CancellationToken cancellationToken)
    {
        try
        {
            IReadOnlyList<StoredFileInfo> files = await storage.GetFilesAsync(cancellationToken);
            return Results.Ok(files.Select(f => StorageDtoMapper.ToUploadFileInfo(f)).ToList());
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            return MediaStorageUnavailable(loggerFactory, exception);
        }
    }

    /// <summary>
    /// Постраничный перечень файлов: <c>?limit=&amp;offset=</c>.
    /// </summary>
    /// <remarks>
    /// Значения из строки запроса ничего не гарантируют, поэтому зажимаются в допустимый диапазон вместо
    /// 400: пагинатору полезнее получить слишком маленькое или слишком большое окно, чем ошибку разбора
    /// параметров, которую он всё равно не сможет обработать осмысленно. Принятые значения возвращаются
    /// в ответе - по ним клиент и двигает следующее смещение.
    /// </remarks>
    private static async Task<IResult> GetFilesPage(
        int? limit,
        int? offset,
        string? search,
        IFileStorageRepository storage,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        int pageSize = Math.Clamp(limit ?? StoragePageLimits.Default, StoragePageLimits.Min, StoragePageLimits.Max);
        int skip = Math.Max(0, offset ?? 0);

        try
        {
            StoredFilePage page = string.IsNullOrWhiteSpace(search)
                ? await storage.GetFilesPageAsync(pageSize, skip, cancellationToken)
                : await storage.SearchFilesPageAsync(search.Trim(), pageSize, skip, cancellationToken);
            return Results.Ok(StorageDtoMapper.ToStorageFilePage(page, pageSize, skip, string.IsNullOrWhiteSpace(search) ? null : search.Trim()));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            return MediaStorageUnavailable(loggerFactory, exception);
        }
    }

    private static IResult MediaStorageUnavailable(ILoggerFactory loggerFactory, Exception exception)
    {
        loggerFactory.CreateLogger("StorageEndpoint").LogError(exception,
            "Не удалось открыть медиахранилище");
        return ApiProblems.Problem(
            StatusCodes.Status503ServiceUnavailable,
            ApiProblemCodes.MediaStorageUnavailable,
            "Хранилище недоступно",
            "Не удалось открыть медиатеку: база данных хранилища недоступна.");
    }

    private static IResult FileNotFound(Guid id) =>
        ApiProblems.Problem(
            StatusCodes.Status404NotFound,
            ApiProblemCodes.FileNotFound,
            "Файл не найден",
            $"Файл {id} не найден в медиатеке.");

    private static async Task<IResult> GetFileInfo(
        Guid id, IFileStorageRepository storage, ILoggerFactory loggerFactory, CancellationToken cancellationToken)
    {
        try
        {
            StoredFileInfo? info = await storage.GetInfoAsync(id, cancellationToken);
            return info == null ? FileNotFound(id) : Results.Ok(StorageDtoMapper.ToUploadFileInfo(info));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            return MediaStorageUnavailable(loggerFactory, exception);
        }
    }

    private static async Task<IResult> DownloadFile(
        Guid id,
        IFileStorageRepository storage,
        HttpContext httpContext,
        CancellationToken cancellationToken,
        bool inline = false)
    {
        StoredFileInfo? info = await storage.GetInfoAsync(id, cancellationToken);
        if (info == null)
            return Results.NotFound();

        Stream content;
        try
        {
            content = await storage.DownloadAsync(id, cancellationToken);
        }
        catch (FileNotFoundException)
        {
            // Запись в индексе есть, файла на диске нет: для клиента это 404.
            return Results.NotFound();
        }

        // Range обязателен для перемотки/докачки в браузере и плеерах.
        if (inline)
        {
            httpContext.Response.Headers[HeaderNames.ContentDisposition] =
                new ContentDispositionHeaderValue("inline") { FileNameStar = info.Filename }.ToString();
            return Results.File(content, info.MimeType, enableRangeProcessing: true);
        }
        return Results.File(content, info.MimeType, info.Filename, enableRangeProcessing: true);
    }

    /// <summary>
    /// JPEG-превью файла. Отдельный эндпоинт, чтобы список файлов не тянул блобы и
    /// картинка кэшировалась браузером по ETag. 404 - превью нет (UI покажет сплэш).
    /// </summary>
    private static async Task<IResult> GetThumbnail(
        Guid id, HttpContext httpContext, IFileStorageRepository storage, CancellationToken cancellationToken)
    {
        byte[]? content = await storage.GetThumbnailAsync(id, cancellationToken);
        if (content is null || content.Length == 0)
            return Results.NotFound();

        var etag = new EntityTagHeaderValue($"\"thumb-{id:N}\"");
        httpContext.Response.Headers[HeaderNames.CacheControl] = "public, max-age=3600";
        return Results.File(content, "image/jpeg", entityTag: etag);
    }

    private static async Task<IResult> DeleteFile(Guid id, IFileStorageRepository storage, CancellationToken cancellationToken)
    {
        try
        {
            bool deleted = await storage.DeleteAsync(id, cancellationToken);
            return deleted ? Results.Ok() : FileNotFound(id);
        }
        catch (IOException ex)
        {
            return ApiProblems.Problem(
                StatusCodes.Status409Conflict,
                ApiProblemCodes.FileInUse,
                "Файл используется",
                $"Файл {id} сейчас используется и не может быть удалён: {ex.Message}");
        }
    }

    private static IResult InitUpload(string? filename, ChunkedUploadStore uploads)
    {
        if (string.IsNullOrWhiteSpace(filename))
        {
            return ApiProblems.Problem(
                StatusCodes.Status400BadRequest,
                ApiProblemCodes.BadRequest,
                "Некорректный запрос",
                "Не указано имя загружаемого файла.");
        }

        var session = uploads.Create(SanitizeFileName(filename));
        return Results.Json(
            new UploadSessionResponse { UploadId = session.Id },
            statusCode: StatusCodes.Status201Created);
    }

    private static async Task<IResult> AppendUploadChunk(
        Guid uploadId,
        long? offset,
        HttpContext httpContext,
        ChunkedUploadStore uploads,
        IOptions<StorageConfig> storageOptions,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        if (offset is null or < 0)
        {
            return ApiProblems.Problem(
                StatusCodes.Status400BadRequest,
                ApiProblemCodes.BadRequest,
                "Некорректный запрос",
                "Не указано смещение части файла.");
        }

        var session = uploads.Find(uploadId);
        if (session is null)
            return UploadSessionNotFound(uploadId);

        var logger = loggerFactory.CreateLogger(nameof(StorageEndpoint));
        var maxUploadBytes = storageOptions.Value.EffectiveMaxUploadBytes;
        var contentLength = httpContext.Request.ContentLength;
        if (offset.Value > maxUploadBytes ||
            (contentLength is > 0 && offset.Value + contentLength.Value > maxUploadBytes))
        {
            uploads.Remove(uploadId);
            return FileTooLarge(maxUploadBytes);
        }

        var removeAfter = false;
        try
        {
            await session.Gate.WaitAsync(cancellationToken);
            try
            {
                if (session.Length != offset.Value)
                {
                    return ApiProblems.Problem(
                        StatusCodes.Status409Conflict,
                        ApiProblemCodes.UploadChunkMismatch,
                        "Нарушен порядок загрузки",
                        $"Ожидалось смещение {session.Length}, получено {offset.Value}.");
                }

                await using var file = new FileStream(session.TempPath, FileMode.Open, FileAccess.Write, FileShare.None,
                    64 * 1024, FileOptions.Asynchronous);
                file.SetLength(offset.Value);
                file.Position = offset.Value;
                var buffer = ArrayPool<byte>.Shared.Rent(64 * 1024);
                long written = 0;
                try
                {
                    int read;
                    while ((read = await httpContext.Request.Body.ReadAsync(
                               buffer.AsMemory(0, 64 * 1024), cancellationToken)) > 0)
                    {
                        written += read;
                        if (offset.Value + written > maxUploadBytes)
                        {
                            removeAfter = true;
                            return FileTooLarge(maxUploadBytes);
                        }

                        await file.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                    }
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(buffer);
                }

                session.Length = offset.Value + written;
                return Results.NoContent();
            }
            finally
            {
                session.Gate.Release();
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            removeAfter = true;
            throw;
        }
        catch (Exception ex)
        {
            removeAfter = true;
            logger.LogError(ex, "Failed to append chunk for upload {UploadId}", uploadId);
            return ApiProblems.Problem(
                StatusCodes.Status500InternalServerError,
                ApiProblemCodes.UploadFailed,
                "Не удалось сохранить файл",
                "Не удалось сохранить часть загружаемого файла.");
        }
        finally
        {
            if (removeAfter)
                uploads.Remove(uploadId);
        }
    }

    private static async Task<IResult> CompleteUpload(
        Guid uploadId,
        IMediaFileBuilder mediaFileService,
        IFileStorageRepository storage,
        IOptions<StorageConfig> storageOptions,
        ChunkedUploadStore uploads,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var logger = loggerFactory.CreateLogger(nameof(StorageEndpoint));
        var session = uploads.Find(uploadId);
        if (session is null)
            return UploadSessionNotFound(uploadId);

        var maxUploadBytes = storageOptions.Value.EffectiveMaxUploadBytes;
        try
        {
            await session.Gate.WaitAsync(cancellationToken);
            try
            {
                if (session.Length == 0)
                {
                    return ApiProblems.Problem(
                        StatusCodes.Status400BadRequest,
                        ApiProblemCodes.EmptyFile,
                        "Пустой файл",
                        "Файл не найден или пуст.");
                }

                if (session.Length > maxUploadBytes)
                    return FileTooLarge(maxUploadBytes);

                await using var content = new FileStream(session.TempPath, FileMode.Open, FileAccess.Read, FileShare.Read,
                    64 * 1024, FileOptions.Asynchronous);
                var mediaFileInfo = await Task.Run(() => mediaFileService.Build(content), cancellationToken);
                if (mediaFileInfo == null)
                    throw new NotSupportedException("Not supported media file");

                var stored = await storage.UploadAsync(session.Filename, content, mediaFileInfo, cancellationToken);
                logger.LogInformation("Uploaded file '{Filename}' ({Length} bytes) as '{Id}'",
                    stored.Filename, stored.Length, stored.Id);
                return Results.Json(
                    StorageDtoMapper.ToUploadFileInfo(stored, includeThumbnail: true),
                    statusCode: StatusCodes.Status201Created);
            }
            finally
            {
                session.Gate.Release();
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (StorageLimitExceededException ex)
        {
            logger.LogWarning(ex, "Rejected '{Filename}': storage limit exceeded", session.Filename);
            return ApiProblems.Problem(
                StatusCodes.Status413PayloadTooLarge,
                ApiProblemCodes.StorageLimitExceeded,
                "Недостаточно места в хранилище",
                ex.Message);
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidDataException)
        {
            logger.LogWarning(ex, "Rejected '{Filename}': not a supported media file", session.Filename);
            return ApiProblems.Problem(
                StatusCodes.Status415UnsupportedMediaType,
                ApiProblemCodes.UnsupportedMediaFile,
                "Неподдерживаемый файл",
                $"Файл «{session.Filename}» не распознан как медиафайл.");
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to store '{Filename}'", session.Filename);
            return ApiProblems.Problem(
                StatusCodes.Status500InternalServerError,
                ApiProblemCodes.UploadFailed,
                "Не удалось сохранить файл",
                $"Не удалось сохранить файл «{session.Filename}».",
                extensions: new Dictionary<string, object?> { ["filename"] = session.Filename });
        }
        finally
        {
            uploads.Remove(uploadId);
        }
    }

    private static IResult CancelUpload(Guid uploadId, ChunkedUploadStore uploads)
    {
        uploads.Remove(uploadId);
        return Results.NoContent();
    }

    private static IResult UploadSessionNotFound(Guid uploadId) =>
        ApiProblems.Problem(
            StatusCodes.Status404NotFound,
            ApiProblemCodes.UploadNotFound,
            "Загрузка не найдена",
            $"Сессия загрузки {uploadId} не найдена или уже завершена.");

    private static IResult FileTooLarge(long maxUploadBytes) =>
        ApiProblems.Problem(
            StatusCodes.Status413PayloadTooLarge,
            ApiProblemCodes.FileTooLarge,
            "Файл слишком большой",
            $"Файл больше допустимого размера ({maxUploadBytes} байт).",
            extensions: new Dictionary<string, object?> { ["maxBytes"] = maxUploadBytes });

    private static async Task<IResult> UploadFile(
        IFormFile file,
        IMediaFileBuilder mediaFileService,
        IFileStorageRepository storage,
        IOptions<StorageConfig> storageOptions,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var logger = loggerFactory.CreateLogger(nameof(StorageEndpoint));
        long maxUploadBytes = storageOptions.Value.EffectiveMaxUploadBytes;

        if (file.Length == 0)
        {
            return ApiProblems.Problem(
                StatusCodes.Status400BadRequest,
                ApiProblemCodes.EmptyFile,
                "Пустой файл",
                "Файл не найден или пуст.");
        }

        if (file.Length > maxUploadBytes)
        {
            return ApiProblems.Problem(
                StatusCodes.Status413PayloadTooLarge,
                ApiProblemCodes.FileTooLarge,
                "Файл слишком большой",
                $"Файл больше допустимого размера ({maxUploadBytes} байт).",
                extensions: new Dictionary<string, object?> { ["maxBytes"] = maxUploadBytes });
        }

        string filename = SanitizeFileName(file.FileName);

        try
        {
            await using Stream content = file.OpenReadStream();

            // Демуксинг/превью - CPU-работа FFmpeg: не держим на ней поток обработки запроса.
            var mediaFileInfo = await Task.Run(() => mediaFileService.Build(content), cancellationToken);
            if (mediaFileInfo == null)
                throw new NotSupportedException("Not supported media file");

            var stored = await storage.UploadAsync(filename, content, mediaFileInfo, cancellationToken);

            logger.LogInformation("Uploaded file '{Filename}' ({Length} bytes) as '{Id}'",
                stored.Filename, stored.Length, stored.Id);

            return Results.Json(StorageDtoMapper.ToUploadFileInfo(stored, includeThumbnail: true), statusCode: StatusCodes.Status201Created);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Клиент оборвал загрузку: отвечать уже некому, хранилище само удалило недописанный файл.
            logger.LogInformation("Upload of '{Filename}' cancelled by client", filename);
            throw;
        }
        catch (StorageLimitExceededException ex)
        {
            logger.LogWarning(ex, "Rejected '{Filename}': storage limit exceeded", filename);
            return ApiProblems.Problem(
                StatusCodes.Status413PayloadTooLarge,
                ApiProblemCodes.StorageLimitExceeded,
                "Недостаточно места в хранилище",
                ex.Message);
        }
        catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            logger.LogWarning(ex, "Rejected '{Filename}': request body too large", filename);
            return ApiProblems.Problem(
                StatusCodes.Status413PayloadTooLarge,
                ApiProblemCodes.FileTooLarge,
                "Файл слишком большой",
                "Размер загружаемого файла превышает лимит сервера.");
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidDataException)
        {
            logger.LogWarning(ex, "Rejected '{Filename}': not a supported media file", filename);
            return ApiProblems.Problem(
                StatusCodes.Status415UnsupportedMediaType,
                ApiProblemCodes.UnsupportedMediaFile,
                "Неподдерживаемый файл",
                $"Файл «{filename}» не распознан как медиафайл.");
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to store '{Filename}'", filename);
            return ApiProblems.Problem(
                StatusCodes.Status500InternalServerError,
                ApiProblemCodes.UploadFailed,
                "Не удалось сохранить файл",
                $"Не удалось сохранить файл «{filename}».",
                extensions: new Dictionary<string, object?> { ["filename"] = filename });
        }
    }

    /// <summary>Оставляем только имя файла: без каталогов, обхода пути и недопустимых символов.</summary>
    private static string SanitizeFileName(string name)
    {
        name = Path.GetFileName(name.Replace('\\', '/').TrimEnd('/'));
        foreach (char invalid in Path.GetInvalidFileNameChars())
            name = name.Replace(invalid, '_');

        name = name.Trim().TrimEnd('.');
        return name.Length == 0 ? Path.GetRandomFileName() : name;
    }
}
