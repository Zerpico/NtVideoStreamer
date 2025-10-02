using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace NtStreamer.Http.Swagger;

internal static class SwaggerAuthenticationExtension
{
    internal static void AddBasic(this SwaggerGenOptions options)
    {
        var basicSecurityScheme = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = "basic",
            Reference = new OpenApiReference { Id = "BasicAuth", Type = ReferenceType.SecurityScheme }
        };

        options.AddSecurityDefinition(basicSecurityScheme.Reference.Id, basicSecurityScheme);
        options.AddSecurityRequirement(new OpenApiSecurityRequirement
        {
            {basicSecurityScheme, new List<string>()}
        });
    }
}
