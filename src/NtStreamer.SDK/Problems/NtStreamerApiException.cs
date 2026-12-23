using System.Net;

namespace NtStreamer.SDK.Problems;

/// <summary>
/// Сервер ответил HTTP-ошибкой. В отличие от транспортной ошибки, здесь есть статус и,
/// для нового сервера, стабильный <see cref="Code"/>, нарушения валидации и <see cref="TraceId"/>.
/// Наследует <see cref="HttpRequestException"/>, чтобы существующие обработчики продолжали работать.
/// </summary>
public sealed class NtStreamerApiException : HttpRequestException
{
    public NtStreamerApiException(
        HttpStatusCode statusCode,
        string code,
        string? title,
        string? detail,
        string? traceId,
        string? type,
        string? instance,
        IReadOnlyDictionary<string, string[]>? errors,
        IReadOnlyList<ProblemViolation>? violations)
        : base(detail ?? title ?? $"Сервер вернул ошибку {(int)statusCode}.", inner: null, statusCode)
    {
        Code = code;
        Title = title;
        Detail = detail;
        TraceId = traceId;
        Type = type;
        Instance = instance;
        Errors = errors;
        Violations = violations;
    }

    /// <summary>Машинный код: <c>validation_failed</c>, <c>media_storage_unavailable</c> и т. п.</summary>
    public string Code { get; }

    public string? Title { get; }

    public string? Detail { get; }

    /// <summary>Идентификатор запроса в логах сервера. Показывается в подробностях ошибки.</summary>
    public string? TraceId { get; }

    public string? Type { get; }

    public string? Instance { get; }

    /// <summary>Готовые сообщения по полям — запасной вариант, если клиент не знает код нарушения.</summary>
    public IReadOnlyDictionary<string, string[]>? Errors { get; }

    /// <summary>Структурированные нарушения валидации для локализации и привязки к полям.</summary>
    public IReadOnlyList<ProblemViolation>? Violations { get; }

    public IReadOnlyDictionary<string, IReadOnlyList<ProblemViolation>> ViolationsByField
    {
        get
        {
            var grouped = new Dictionary<string, List<ProblemViolation>>(StringComparer.OrdinalIgnoreCase);
            foreach (var violation in Violations ?? [])
            {
                if (string.IsNullOrWhiteSpace(violation.Field))
                    continue;

                if (!grouped.TryGetValue(violation.Field, out var list))
                    grouped[violation.Field] = list = [];
                list.Add(violation);
            }

            return grouped.ToDictionary(
                pair => pair.Key,
                pair => (IReadOnlyList<ProblemViolation>)pair.Value,
                StringComparer.OrdinalIgnoreCase);
        }
    }

    public static NtStreamerApiException FromResponse(HttpStatusCode statusCode, ProblemResponse? problem)
    {
        var code = string.IsNullOrWhiteSpace(problem?.Code) ? DefaultCode(statusCode) : problem.Code!;
        return new NtStreamerApiException(
            statusCode,
            code,
            problem?.Title,
            problem?.Detail,
            problem?.TraceId,
            problem?.Type,
            problem?.Instance,
            problem?.Errors,
            problem?.Violations);
    }

    private static string DefaultCode(HttpStatusCode statusCode) => statusCode switch
    {
        HttpStatusCode.BadRequest => "bad_request",
        HttpStatusCode.Unauthorized => "unauthorized",
        HttpStatusCode.Forbidden => "forbidden",
        HttpStatusCode.NotFound => "not_found",
        HttpStatusCode.Conflict => "conflict",
        HttpStatusCode.RequestEntityTooLarge => "payload_too_large",
        HttpStatusCode.UnsupportedMediaType => "unsupported_media_type",
        HttpStatusCode.TooManyRequests => "rate_limited",
        HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout => "server_unavailable",
        >= HttpStatusCode.InternalServerError => "server_error",
        _ => "http_error",
    };
}
