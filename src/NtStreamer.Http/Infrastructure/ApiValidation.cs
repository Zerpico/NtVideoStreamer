using Microsoft.AspNetCore.Http;
using NtStreamer.SDK.Problems;

namespace NtStreamer.Http.Infrastructure;

/// <summary>Нарушение валидации запроса. Поле — путь параметра/JSON-свойства, а не подпись интерфейса.</summary>
internal sealed record ApiViolation(
    string? Field,
    string Code,
    string Message,
    IReadOnlyDictionary<string, object?>? Params = null);

/// <summary>Сбор ошибок валидации запроса: все нарушения возвращаются одним ответом.</summary>
internal sealed class ApiValidation
{
    private readonly List<ApiViolation> _violations = [];

    public bool HasErrors => _violations.Count > 0;

    public IReadOnlyList<ApiViolation> Violations => _violations;

    public ApiValidation Required(string field, string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            Add(field, ApiProblemCodes.Required, "Поле обязательно для заполнения.");
        return this;
    }

    public ApiValidation MaxLength(string field, string? value, int maxLength)
    {
        if (value is not null && value.Length > maxLength)
        {
            Add(field, ApiProblemCodes.TooLong,
                $"Длина не должна превышать {maxLength} символов.",
                new Dictionary<string, object?> { ["max"] = maxLength });
        }

        return this;
    }

    public ApiValidation Range(string field, int value, int min, int max)
    {
        if (value < min || value > max)
        {
            Add(field, ApiProblemCodes.OutOfRange,
                $"Значение должно быть от {min} до {max}.",
                new Dictionary<string, object?> { ["min"] = min, ["max"] = max });
        }

        return this;
    }

    public ApiValidation Add(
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
