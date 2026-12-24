using FluentValidation;

namespace NtStreamer.Http.Validation.FluentValidation;

internal static class FluentRuleExtensions
{
    public static IRuleBuilderOptions<T, TProperty> WithApi<T, TProperty>(
        this IRuleBuilderOptions<T, TProperty> rule,
        string code,
        string message,
        IReadOnlyDictionary<string, object?>? parameters = null)
    {
        rule.WithErrorCode(code).WithMessage(message);
        if (parameters is not null)
            rule.WithState(_ => parameters);
        return rule;
    }

    public static IReadOnlyDictionary<string, object?> RangeParams(int min, int max) =>
        new Dictionary<string, object?> { ["min"] = min, ["max"] = max };
}
