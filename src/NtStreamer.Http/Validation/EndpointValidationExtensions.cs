using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace NtStreamer.Http.Validation;

internal sealed class ValidationEndpointFilter<TValidator> : IEndpointFilter
    where TValidator : IEndpointRequestValidator, new()
{
    private readonly TValidator _validator = new();

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        foreach (var argument in context.Arguments)
        {
            if (argument is null)
                continue;

            var validation = _validator.Validate(argument);
            if (validation is { HasErrors: true })
                return validation.ToResult();
        }

        return await next(context);
    }
}

internal static class EndpointValidationExtensions
{
    /// <summary>
    /// Добавляет явно указанный валидатор запроса. Валидатор создаётся напрямую, без DI-сканирования
    /// и рефлексии, поэтому endpoint и правила остаются совместимы с trimming.
    /// </summary>
    public static RouteHandlerBuilder WithValidation<TValidator>(this RouteHandlerBuilder builder)
        where TValidator : IEndpointRequestValidator, new()
    {
        builder.AddEndpointFilter(new ValidationEndpointFilter<TValidator>());
        return builder;
    }
}
