namespace NtStreamer.SDK.Problems;

/// <summary>
/// Ответ сервера в формате RFC 9457 ProblemDetails с расширениями NtStreamer:
/// стабильным <see cref="Code"/>, идентификатором для логов и структурированными нарушениями.
/// </summary>
public sealed record ProblemResponse(
    int? Status,
    string? Title,
    string? Detail,
    string? Type = null,
    string? Instance = null,
    string? Code = null,
    string? TraceId = null,
    Dictionary<string, string[]>? Errors = null,
    List<ProblemViolation>? Violations = null);
