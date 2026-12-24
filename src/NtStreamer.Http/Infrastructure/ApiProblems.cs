using System.Diagnostics;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using NtStreamer.SDK.Problems;
using NtStreamer.SDK.Serialization;

namespace NtStreamer.Http.Infrastructure;

/// <summary>Отложенная запись ProblemDetails: HttpContext передаёт конвейер при выполнении результата.</summary>
internal sealed class ApiProblemResult(
    int statusCode,
    string code,
    string title,
    string detail,
    IReadOnlyList<ApiViolation>? violations,
    IReadOnlyDictionary<string, object?>? extensions) : IResult
{
    public async Task ExecuteAsync(HttpContext httpContext)
    {
        var problem = ApiProblems.CreateResponse(httpContext, statusCode, code, title, detail, violations, extensions);
        httpContext.Response.StatusCode = statusCode;
        await httpContext.Response.WriteAsJsonAsync(
            problem,
            NtStreamerJsonContext.Default.ProblemResponse,
            contentType: "application/problem+json",
            cancellationToken: httpContext.RequestAborted);
    }
}

internal static class ApiProblems
{
    private const string TypeBase = "https://ntstreamer.local/problems/";

    /// <summary>
    /// Результат ошибки без привязки к HttpContext. Контекст понадобится только при выполнении
    /// результата — для instance и traceId, поэтому обработчики остаются обычными функциями.
    /// </summary>
    public static IResult Problem(
        int statusCode,
        string code,
        string title,
        string detail,
        IReadOnlyList<ApiViolation>? violations = null,
        IReadOnlyDictionary<string, object?>? extensions = null) =>
        new ApiProblemResult(statusCode, code, title, detail, violations, extensions);

    public static ProblemDetails Create(
        HttpContext httpContext,
        int statusCode,
        string code,
        string title,
        string detail,
        IReadOnlyList<ApiViolation>? violations = null,
        IReadOnlyDictionary<string, object?>? extensions = null)
    {
        var problem = new ProblemDetails
        {
            Type = TypeUri(code),
            Title = title,
            Status = statusCode,
            Detail = detail,
            Instance = httpContext.Request.Path.Value,
        };

        problem.Extensions["code"] = code;
        problem.Extensions["traceId"] = GetTraceId(httpContext);

        if (violations is { Count: > 0 })
        {
            problem.Extensions["violations"] = violations.Select(violation => new Dictionary<string, object?>
            {
                ["field"] = violation.Field,
                ["code"] = violation.Code,
                ["message"] = violation.Message,
                ["params"] = violation.Params,
            }).ToList();

            var errors = violations
                .Where(violation => !string.IsNullOrWhiteSpace(violation.Field))
                .GroupBy(violation => violation.Field!, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(
                    group => group.Key,
                    group => group.Select(violation => violation.Message).Distinct().ToArray(),
                    StringComparer.OrdinalIgnoreCase);

            if (errors.Count > 0)
                problem.Extensions["errors"] = errors;
        }

        if (extensions is not null)
        {
            foreach (var (name, value) in extensions)
                problem.Extensions[name] = value;
        }

        return problem;
    }

    /// <summary>
    /// Создаёт типизированный документ для записи через source-generated JSON.
    /// Это важно для trimmed-сборки: словари и вложенные объекты в ProblemDetails.Extensions
    /// без метаданных там не сериализуются.
    /// </summary>
    public static ProblemResponse CreateResponse(
        HttpContext httpContext,
        int statusCode,
        string code,
        string title,
        string detail,
        IReadOnlyList<ApiViolation>? violations = null,
        IReadOnlyDictionary<string, object?>? extensions = null)
    {
        List<ProblemViolation>? violationDocuments = null;
        Dictionary<string, string[]>? errors = null;

        if (violations is { Count: > 0 })
        {
            violationDocuments = violations.Select(violation => new ProblemViolation(
                violation.Field,
                violation.Code,
                violation.Message,
                ToJsonParameters(violation.Params))).ToList();

            errors = violations
                .Where(violation => !string.IsNullOrWhiteSpace(violation.Field))
                .GroupBy(violation => violation.Field!, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(
                    group => group.Key,
                    group => group.Select(violation => violation.Message).Distinct().ToArray(),
                    StringComparer.OrdinalIgnoreCase);
            if (errors.Count == 0)
                errors = null;
        }

        return new ProblemResponse
        {
            Status = statusCode,
            Title = title,
            Detail = detail,
            Type = TypeUri(code),
            Instance = httpContext.Request.Path.Value,
            Code = code,
            TraceId = GetTraceId(httpContext),
            Errors = errors,
            Violations = violationDocuments,
            Extra = ToJsonParameters(extensions),
        };
    }

    private static Dictionary<string, JsonElement>? ToJsonParameters(IReadOnlyDictionary<string, object?>? parameters)
    {
        if (parameters is not { Count: > 0 })
            return null;

        var result = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var (name, value) in parameters)
        {
            result[name] = value switch
            {
                null => JsonDocument.Parse("null").RootElement.Clone(),
                int number => JsonSerializer.SerializeToElement(number, NtStreamerJsonContext.Default.Int32),
                bool flag => JsonSerializer.SerializeToElement(flag, NtStreamerJsonContext.Default.Boolean),
                string text => JsonSerializer.SerializeToElement(text, NtStreamerJsonContext.Default.String),
                string[] array => JsonSerializer.SerializeToElement(array, NtStreamerJsonContext.Default.StringArray),
                IEnumerable<string> sequence => JsonSerializer.SerializeToElement(sequence.ToArray(), NtStreamerJsonContext.Default.StringArray),
                _ => JsonSerializer.SerializeToElement(value.ToString(), NtStreamerJsonContext.Default.String),
            };
        }

        return result;
    }

    public static void Customize(ProblemDetailsContext context)
    {
        var httpContext = context.HttpContext;
        var problem = context.ProblemDetails;

        problem.Status ??= httpContext.Response.StatusCode;
        if (string.IsNullOrWhiteSpace(problem.Instance))
            problem.Instance = httpContext.Request.Path.Value;

        if (!problem.Extensions.ContainsKey("traceId"))
            problem.Extensions["traceId"] = GetTraceId(httpContext);

        if (!problem.Extensions.ContainsKey("code"))
            problem.Extensions["code"] = DefaultCodeForStatus(problem.Status ?? 500);

        if (string.IsNullOrWhiteSpace(problem.Title))
            problem.Title = DefaultTitleForStatus(problem.Status ?? 500);
    }

    public static string GetTraceId(HttpContext httpContext) =>
        Activity.Current?.Id ?? httpContext.TraceIdentifier;

    public static string DefaultCodeForStatus(int statusCode) => statusCode switch
    {
        StatusCodes.Status400BadRequest => ApiProblemCodes.BadRequest,
        StatusCodes.Status401Unauthorized => ApiProblemCodes.Unauthorized,
        StatusCodes.Status403Forbidden => ApiProblemCodes.Forbidden,
        StatusCodes.Status404NotFound => ApiProblemCodes.NotFound,
        StatusCodes.Status409Conflict => ApiProblemCodes.Conflict,
        StatusCodes.Status413PayloadTooLarge => ApiProblemCodes.PayloadTooLarge,
        StatusCodes.Status415UnsupportedMediaType => ApiProblemCodes.UnsupportedMediaType,
        StatusCodes.Status429TooManyRequests => ApiProblemCodes.RateLimited,
        StatusCodes.Status502BadGateway or StatusCodes.Status503ServiceUnavailable or StatusCodes.Status504GatewayTimeout =>
            ApiProblemCodes.ServerUnavailable,
        >= StatusCodes.Status500InternalServerError => ApiProblemCodes.ServerError,
        _ => ApiProblemCodes.HttpError,
    };

    private static string DefaultTitleForStatus(int statusCode) => statusCode switch
    {
        StatusCodes.Status400BadRequest => "Некорректный запрос",
        StatusCodes.Status401Unauthorized => "Требуется авторизация",
        StatusCodes.Status403Forbidden => "Доступ запрещён",
        StatusCodes.Status404NotFound => "Не найдено",
        StatusCodes.Status409Conflict => "Конфликт состояния",
        StatusCodes.Status413PayloadTooLarge => "Слишком большой запрос",
        StatusCodes.Status415UnsupportedMediaType => "Неподдерживаемый формат",
        StatusCodes.Status429TooManyRequests => "Слишком много запросов",
        StatusCodes.Status502BadGateway or StatusCodes.Status503ServiceUnavailable or StatusCodes.Status504GatewayTimeout =>
            "Сервер временно недоступен",
        >= StatusCodes.Status500InternalServerError => "Внутренняя ошибка сервера",
        _ => "Ошибка запроса",
    };

    private static string TypeUri(string code) => TypeBase + code.Replace('_', '-');
}
