using FluentValidation.Results;
using NtStreamer.Http.Infrastructure;
using NtStreamer.SDK.Problems;

namespace NtStreamer.Http.Validation.FluentValidation;

/// <summary>Преобразует результат FluentValidation в единый ApiValidationResult без рефлексии.</summary>
internal static class FluentValidationAdapter
{
    public static ApiValidationResult ToApiValidationResult(this ValidationResult result)
    {
        var validation = new ApiValidationResult();

        foreach (var failure in result.Errors)
        {
            var parameters = failure.CustomState as IReadOnlyDictionary<string, object?>;
            var code = string.IsNullOrWhiteSpace(failure.ErrorCode)
                ? ApiProblemCodes.InvalidValue
                : failure.ErrorCode;

            validation.Add(ToFieldPath(failure.PropertyName), code, failure.ErrorMessage, parameters);
        }

        return validation;
    }

    /// <summary>Transcoding.Video.Width -> transcoding.video.width: путь совпадает с JSON-полями запроса.</summary>
    private static string ToFieldPath(string propertyName) =>
        string.Join('.', propertyName
            .Split('.', StringSplitOptions.RemoveEmptyEntries)
            .Select(segment => char.ToLowerInvariant(segment[0]) + segment[1..]));
}
