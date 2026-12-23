using System.Text.Json;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NtStreamer.SDK.Problems;

namespace NtStreamer.Http.Infrastructure;

/// <summary>
/// Необработанные исключения API превращаются в ProblemDetails с traceId.
/// Текст исключения и стек остаются в логах и не попадают пользователю.
/// </summary>
internal sealed class ApiExceptionHandler(
    ILogger<ApiExceptionHandler> logger,
    IHostEnvironment environment) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        if (httpContext.Response.HasStarted)
            return false;

        // В Development не-API ошибки показываем стандартной страницей разработчика.
        if (environment.IsDevelopment() && !httpContext.Request.Path.StartsWithSegments("/api"))
            return false;

        if (exception is OperationCanceledException && httpContext.RequestAborted.IsCancellationRequested)
        {
            logger.LogDebug("Запрос {Method} {Path} отменён клиентом",
                httpContext.Request.Method, httpContext.Request.Path);
            return true;
        }

        int statusCode;
        string code;
        string title;
        string detail;

        switch (exception)
        {
            case BadHttpRequestException { InnerException: JsonException } or JsonException:
                statusCode = StatusCodes.Status400BadRequest;
                code = ApiProblemCodes.InvalidJson;
                title = "Некорректный запрос";
                detail = "Тело запроса не является корректным JSON.";
                logger.LogWarning(exception, "Некорректный JSON в запросе {Method} {Path}",
                    httpContext.Request.Method, httpContext.Request.Path);
                break;

            case BadHttpRequestException badRequest:
                statusCode = badRequest.StatusCode;
                code = ApiProblems.DefaultCodeForStatus(statusCode);
                title = statusCode switch
                {
                    StatusCodes.Status413PayloadTooLarge => "Слишком большой запрос",
                    StatusCodes.Status415UnsupportedMediaType => "Неподдерживаемый формат",
                    _ => "Некорректный запрос",
                };
                detail = statusCode switch
                {
                    StatusCodes.Status413PayloadTooLarge => "Размер запроса превышает допустимый лимит.",
                    StatusCodes.Status415UnsupportedMediaType => "Формат тела запроса не поддерживается.",
                    _ => "Параметры запроса имеют неверный формат.",
                };
                logger.LogWarning(exception, "Некорректный запрос {Method} {Path}",
                    httpContext.Request.Method, httpContext.Request.Path);
                break;

            default:
                statusCode = StatusCodes.Status500InternalServerError;
                code = ApiProblemCodes.ServerError;
                title = "Внутренняя ошибка сервера";
                detail = "Не удалось выполнить операцию. Попробуйте ещё раз чуть позже.";
                logger.LogError(exception, "Необработанная ошибка при обработке {Method} {Path}",
                    httpContext.Request.Method, httpContext.Request.Path);
                break;
        }

        await ApiProblems.Problem(statusCode, code, title, detail).ExecuteAsync(httpContext);
        return true;
    }
}
