using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi.Models;
using NtStreamer.Http.Authentication;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace NtStreamer.Http.Swagger;

internal static class SwaggerAuthenticationExtension
{
    internal static void AddBasic(this SwaggerGenOptions options)
    {
        options.AddSecurityDefinition("basic", new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,            
            Scheme = BasicAuthenticationHandler.SchemeName,
            Description = "Authorization header using the Basic scheme."
        });

        options.AddSecurityRequirement(new OpenApiSecurityRequirement
        {
            {
                new OpenApiSecurityScheme
                {
                    Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "basic" }
                },
                []
            }
        });
    }

    internal static void AddJWT(this SwaggerGenOptions options)
    {
        options.AddSecurityDefinition("bearer", new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            BearerFormat = "JWT",
            Description = "JWT Authorization header using the Bearer scheme."
        });
        options.AddSecurityRequirement(new OpenApiSecurityRequirement
        {
            {
                new OpenApiSecurityScheme
                {
                    Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "bearer" }
                },
                []
            }
        });
    }
}