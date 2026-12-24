using NtStreamer.Http.Infrastructure;

namespace NtStreamer.Http.Validation;

/// <summary>
/// Валидатор, который можно явно указать в объявлении endpoint’а через <c>WithValidation&lt;T&gt;()</c>.
/// Возвращает null, если аргумент не является валидируемым запросом.
/// </summary>
internal interface IEndpointRequestValidator
{
    ApiValidationResult? Validate(object argument);
}
