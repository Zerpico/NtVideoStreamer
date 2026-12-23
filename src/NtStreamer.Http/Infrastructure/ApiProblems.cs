using System.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using NtStreamer.SDK.Problems;
using Microsoft.Extensions.DependencyInjection;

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
        var problem = ApiProblems.Create(httpContext, statusCode, code, title, detail, violations, extensions);
        var problemService = httpContext.RequestServices.GetService<IProblemDetailsService>();
        if (problemService is not null
            && await problemService.TryWriteAsync(new ProblemDetailsContext
            {
                HttpContext = httpContext,
                ProblemDetails = problem,
            }))
        {
            return;
        }

        httpContext.Response.StatusCode = statusCode;
        await httpContext.Response.WriteAsJsonAsync(problem, options: null, contentType: "application/problem+json");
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
