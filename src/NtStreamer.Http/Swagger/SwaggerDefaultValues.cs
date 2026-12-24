using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace NtStreamer.Http.Swagger;

/// <summary>
/// Operation filter OpenAPI/Swashbuckle: документирует то, что пришло, но не используется.
/// Нужен из-за багов SwaggerGenerator - когда починят и выпустят, класс можно удалить.
/// </summary>
public class SwaggerDefaultValues : IOperationFilter
{
    /// <inheritdoc />
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        var apiDescription = context.ApiDescription;
        operation.Deprecated |= apiDescription.IsDeprecated
            || apiDescription.ActionDescriptor.EndpointMetadata.OfType<ObsoleteAttribute>().Any();

        foreach (var responseType in context.ApiDescription.SupportedResponseTypes)
        {
            var responseKey = responseType.IsDefaultResponse ? "default" : responseType.StatusCode.ToString();
            if (operation.Responses == null)
                continue;
            if (operation.Responses.TryGetValue(responseKey, out var response) &&
                response.Content is { } content)
            {
                foreach (var contentType in content.Keys.ToArray())
                {
                    if (!responseType.ApiResponseFormats.Any(x => x.MediaType == contentType))
                    {
                        content.Remove(contentType);
                    }
                }
            }

            if (operation.Parameters == null)
            {
                return;
            }

            // REF: https://github.com/domaindrivendev/Swashbuckle.AspNetCore/issues/412
            // REF: https://github.com/domaindrivendev/Swashbuckle.AspNetCore/pull/413
            foreach (var parameter in operation.Parameters)
            {
                var description = apiDescription.ParameterDescriptions
                    .FirstOrDefault(p => string.Equals(p.Name, parameter.Name, StringComparison.OrdinalIgnoreCase));
                if (description is null)
                    continue;

                parameter.Description ??= description.ModelMetadata?.Description;
            }
        }
    }
}