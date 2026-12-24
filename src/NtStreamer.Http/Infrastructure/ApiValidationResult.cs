using Microsoft.AspNetCore.Http;
using NtStreamer.SDK.Problems;

namespace NtStreamer.Http.Infrastructure;

/// <summary>Нарушение валидации запроса. Поле — путь параметра/JSON-свойства, а не подпись интерфейса.</summary>
internal sealed record ApiViolation(
    string? Field,
    string Code,
    string Message,
    IReadOnlyDictionary<string, object?>? Params = null);

/// <summary>
/// Результат валидации запроса. Сам правила не проверяет: нарушения собирают FluentValidation-валидаторы
/// или доменные проверки, а этот тип только приводит их к единому HTTP-ответу.
/// </summary>
internal sealed class ApiValidationResult
{
    private readonly List<ApiViolation> _violations = [];

    public bool HasErrors => _violations.Count > 0;

    public IReadOnlyList<ApiViolation> Violations => _violations;

    public ApiValidationResult Add(
        string? field,
        string code,
        string message,
        IReadOnlyDictionary<string, object?>? parameters = null)
    {
        _violations.Add(new ApiViolation(field, code, message, parameters));
        return this;
    }

    public IResult ToResult(string? detail = null) =>
        ApiProblems.Problem(
            StatusCodes.Status400BadRequest,
            ApiProblemCodes.ValidationFailed,
            "Ошибка валидации",
            detail ?? "Проверьте заполнение полей.",
            _violations);
}
