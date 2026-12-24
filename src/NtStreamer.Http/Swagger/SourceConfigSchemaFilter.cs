using System.Text.Json.Nodes;
using Microsoft.OpenApi;
using NtStreamer.SDK.Models;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace NtStreamer.Http.Swagger;

/// <summary>
/// Swashbuckle не переносит System.Text.Json-полиморфизм ([JsonDerivedType]) в OpenAPI.
/// Добавляем дискриминатор type в базовую схему и обязательное поле type в схемы наследников.
/// </summary>
internal sealed class SourceConfigSchemaFilter : ISchemaFilter
{
    public void Apply(IOpenApiSchema schema, SchemaFilterContext context)
    {
        if (schema is not OpenApiSchema openApiSchema)
            return;

        if (context.Type == typeof(SourceConfig))
        {
            openApiSchema.Discriminator = new OpenApiDiscriminator { PropertyName = "type" };
        }
        else if (context.Type == typeof(FileSourceConfig))
        {
            AddTypeDiscriminator(openApiSchema, "file");
        }
        else if (context.Type == typeof(GeneratorSourceConfig))
        {
            AddTypeDiscriminator(openApiSchema, "generator");
        }
        else if (context.Type == typeof(DeviceSourceConfig))
        {
            AddTypeDiscriminator(openApiSchema, "device");
        }
    }

    private static void AddTypeDiscriminator(OpenApiSchema schema, string value)
    {
        schema.Properties ??= new Dictionary<string, IOpenApiSchema>();
        schema.Properties["type"] = new OpenApiSchema
        {
            Type = JsonSchemaType.String,
            Enum = [JsonValue.Create(value)!],
        };
        schema.Required ??= new HashSet<string>();
        schema.Required.Add("type");
    }
}
