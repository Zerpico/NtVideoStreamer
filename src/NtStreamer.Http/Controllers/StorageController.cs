using Asp.Versioning.Builder;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;
using NtStreamer.Core.Abstractions.Codecs;
using NtStreamer.Core.Access;
using NtStreamer.Core.Configuration;
using NtStreamer.Http.Mappers;
using NtStreamer.Infrastructure.Contracts;
using NtStreamer.Infrastructure.Models;
using NtStreamer.SDK.Models;
using NtStreamer.SDK.Models.Responses;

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

    private static async Task<IResult> GetAllFiles(IFileStorageRepository storage, CancellationToken cancellationToken)
    {
        IReadOnlyList<StoredFileInfo> files = await storage.GetFilesAsync(cancellationToken);
        return Results.Ok(files.Select(f => DtoMapper.ToUploadFileInfo(f)).ToList());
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
        CancellationToken cancellationToken)
    {
        int pageSize = Math.Clamp(limit ?? StoragePageLimits.Default, StoragePageLimits.Min, StoragePageLimits.Max);
        int skip = Math.Max(0, offset ?? 0);

        StoredFilePage page = string.IsNullOrWhiteSpace(search)
            ? await storage.GetFilesPageAsync(pageSize, skip, cancellationToken)
            : await storage.SearchFilesPageAsync(search.Trim(), pageSize, skip, cancellationToken);
        return Results.Ok(DtoMapper.ToStorageFilePage(page, pageSize, skip, string.IsNullOrWhiteSpace(search) ? null : search.Trim()));
    }

    private static async Task<IResult> GetFileInfo(Guid id, IFileStorageRepository storage, CancellationToken cancellationToken)
    {
        StoredFileInfo? info = await storage.GetInfoAsync(id, cancellationToken);
        return info == null ? Results.NotFound() : Results.Ok(DtoMapper.ToUploadFileInfo(info));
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

    private static async Task<IResult> DeleteFile(Guid id, HttpContext httpContext, IServerAccessPolicy accessPolicy,
        IFileStorageRepository storage, CancellationToken cancellationToken)
    {
        if (accessPolicy.IsDemoMode)
            return DemoModeProblem.Create(httpContext);

        try
        {
            bool deleted = await storage.DeleteAsync(id, cancellationToken);
            return deleted ? Results.Ok() : Results.NotFound();
        }
        catch (IOException ex)
        {
            return Results.Problem(
                title: "File is in use",
                detail: ex.Message,
                statusCode: StatusCodes.Status409Conflict);
        }
    }

    private static async Task<IResult> UploadFile(
        IFormFile file,
        IMediaFileBuilder mediaFileService,
        IFileStorageRepository storage,
        IOptions<StorageConfig> storageOptions,
        ILoggerFactory loggerFactory,
        HttpContext httpContext,
        IServerAccessPolicy accessPolicy,
        CancellationToken cancellationToken)
    {
        if (accessPolicy.IsDemoMode)
            return DemoModeProblem.Create(httpContext);

        var logger = loggerFactory.CreateLogger(nameof(StorageEndpoint));
        long maxUploadBytes = storageOptions.Value.EffectiveMaxUploadBytes;

        if (file.Length == 0)
        {
            return Results.Problem(
                title: "Empty file",
                detail: "Файл не найден или пуст",
                statusCode: StatusCodes.Status400BadRequest);
        }

        if (file.Length > maxUploadBytes)
        {
            return Results.Problem(
                title: "File is too large",
                detail: $"Файл больше допустимого размера ({maxUploadBytes} байт).",
                statusCode: StatusCodes.Status413PayloadTooLarge);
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

            return Results.Json(DtoMapper.ToUploadFileInfo(stored, includeThumbnail: true), statusCode: StatusCodes.Status201Created);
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
            return Results.Problem(
                title: "Storage limit exceeded",
                detail: ex.Message,
                statusCode: StatusCodes.Status413PayloadTooLarge);
        }
        catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            logger.LogWarning(ex, "Rejected '{Filename}': request body too large", filename);
            return Results.Problem(
                title: "File is too large",
                detail: "Размер загружаемого файла превышает лимит сервера.",
                statusCode: StatusCodes.Status413PayloadTooLarge);
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidDataException)
        {
            logger.LogWarning(ex, "Rejected '{Filename}': not a supported media file", filename);
            return Results.Problem(
                title: "Unsupported media file",
                detail: $"Файл '{filename}' не распознан как медиафайл",
                statusCode: StatusCodes.Status415UnsupportedMediaType);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to store '{Filename}'", filename);
            return Results.Problem(
                title: "Upload failed",
                detail: $"Не удалось сохранить файл '{filename}'",
                statusCode: StatusCodes.Status500InternalServerError);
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
