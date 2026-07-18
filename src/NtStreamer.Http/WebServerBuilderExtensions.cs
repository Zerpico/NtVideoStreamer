using Asp.Versioning;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.HttpLogging;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NtStreamer.Core.Configuration;
using NtStreamer.Http.Authentication;
using NtStreamer.Http.JsonAccess;
using NtStreamer.Http.Swagger;
using Swashbuckle.AspNetCore.SwaggerGen;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication;
using NtStreamer.Application.Configuration;

namespace NtStreamer.Http;

public static class WebServerBuilderExtensions
{
    private const string BitHealthEndpointPath = "/health";
    private const string BitAlivenessEndpointPath = "/alive";
    private const string BitHealthCheckPolicyName = "HealthChecks";

    private static IPAddress GetPhysicalIpAddress()
    {
        var result = IPAddress.Any;
        foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
        {
            var address = ni.GetIPProperties().GatewayAddresses.FirstOrDefault();
            if (address == null || address.Address.ToString().Equals("0.0.0.0")) continue;
            if (ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;

            foreach (var ip in ni.GetIPProperties().UnicastAddresses)
            {
                if (ip.Address.AddressFamily == AddressFamily.InterNetwork)
                {
                    result = ip.Address;
                }
            }
        }
        return result;
    }

    public static WebApplicationBuilder UseHttpServer(this WebApplicationBuilder builder)
    {
        builder.Services.ConfigureServices();
        builder.WebHost.ConfigureKestrel((context, serverOptions) =>
        {
            var myConfigOptions = serverOptions.ApplicationServices.GetService<IOptions<ServerConfig>>();
            int port = myConfigOptions?.Value.Http?.Port ?? 0;
            // serverOptions.Listen(GetPhysicalIpAddress(), port > 0 ? port : 5000);
            serverOptions.Listen(IPAddress.Any, port > 0 ? port : 5000);
        });
        return builder;
    }

    private static void ConfigureServices(this IServiceCollection services)
    {
        services.AddProblemDetails();
        services.AddAntiforgery();
        services.AddAuthentication(opt =>
        {
            opt.DefaultAuthenticateScheme = BasicAuthenticationHandler.SchemeName;
            opt.DefaultChallengeScheme = BasicAuthenticationHandler.SchemeName;
        })
            .AddScheme<AuthenticationSchemeOptions, BasicAuthenticationHandler>(BasicAuthenticationHandler.SchemeName, null);
        services.AddAuthorization();

        services.AddRequestTimeouts(
            configure: static timeouts =>
                timeouts.AddPolicy("HealthChecks", TimeSpan.FromSeconds(5)));

        services.AddOutputCache(
            configureOptions: static caching =>
                caching.AddPolicy("HealthChecks",
                    build: static policy => policy.Expire(TimeSpan.FromSeconds(10))));

        services.AddHealthChecks()
            .AddCheck("self", () => HealthCheckResult.Healthy(), ["live"]);

        services.AddCors(options =>
            options.AddPolicy("wasm", policy => policy.WithOrigins("http://localhost:5183")
                .AllowAnyHeader()
                .AllowAnyMethod()
                .AllowCredentials()
            ));

        services.AddEndpointsApiExplorer();
        //Добавляем поддержку версионирования
        services.AddApiVersioning(options =>
            {
                options.DefaultApiVersion = new ApiVersion(1);
                options.ReportApiVersions = true;
                options.AssumeDefaultVersionWhenUnspecified = false;
                options.ApiVersionReader = new UrlSegmentApiVersionReader();
            })
            .AddApiExplorer(options =>
            {
                options.GroupNameFormat = "'v'V";
                options.SubstituteApiVersionInUrl = true;
                options.DefaultApiVersion = new ApiVersion(1);
            });

        services.ConfigureHttpJsonOptions(options => ConfigureJsonSerializerOptions(options.SerializerOptions));
        services.Configure<JsonOptions>(options => ConfigureJsonSerializerOptions(options.JsonSerializerOptions));
        services.Configure<JsonSerializerOptions>(ConfigureJsonSerializerOptions);

        services.Configure<HttpLoggingOptions>(options =>
        {
            options.LoggingFields = HttpLoggingFields.Request;
            //  No need to filter here, the interceptor will handle that.
        });
        services.AddTransient<IConfigureOptions<SwaggerGenOptions>, ConfigureSwaggerOptions>();
        services.AddSwaggerGen(options =>
        {
            options.UseOneOfForPolymorphism();
            options.AddBasic();
            options.AddJWT();
            options.OperationFilter<SwaggerDefaultValues>();
            options.DescribeAllParametersInCamelCase();
        });
    }

    public static WebApplication ConfigureHttp(this WebApplication app)
    {
        app.UseRouting();
        app.UseAntiforgery();
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseRouting();

        var apiVersionSet = app.NewApiVersionSet()
               .HasApiVersion(new ApiVersion(1))
               .ReportApiVersions()
               .Build();

        app.MapMinimalEndpoints(apiVersionSet);

        if (app.Environment.IsDevelopment())
        {
            app.UseCors("wasm");
            app.UseDeveloperExceptionPage();
            app.UseSwagger();
            app.UseSwaggerUI(options =>
            {
                options.ConfigObject.AdditionalItems.Add("syntaxHighlight", false);
                // Build a swagger endpoint for each discovered API version
                foreach (var description in app.DescribeApiVersions())
                {
                    var url = $"/swagger/{description.GroupName}/swagger.json";
                    var name = description.GroupName.ToUpperInvariant();
                    options.SwaggerEndpoint(url, name);
                }
            });
        }

        var cachePeriod = app.Environment.IsDevelopment() ? "600" : "2592000";

        app.AddHealthChecks();
        app.UseDefaultFiles();
        app.UseStaticFiles(new StaticFileOptions
        {
            OnPrepareResponse = ctx =>
            {
                ctx.Context.Response.Headers.Add("Cache-Control", $"public, max-age={cachePeriod}");
            },
            ServeUnknownFileTypes = true
        });
        app.MapFallbackToFile("/index.html");
        return app;
    }

    private static void ConfigureJsonSerializerOptions(JsonSerializerOptions options)
    {
        options.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
        options.PropertyNameCaseInsensitive = true;
        options.ReferenceHandler = ReferenceHandler.IgnoreCycles;
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
        options.TypeInfoResolverChain.Insert(0, AppJsonSerializerContext.Default);
        options.TypeInfoResolverChain.Insert(1, SerializationConfigContext.Default);
    }

    private static void AddHealthChecks(this IEndpointRouteBuilder builder)
    {
        var healthChecks = builder.MapGroup("");

        healthChecks
            .CacheOutput(BitHealthCheckPolicyName)
            .WithRequestTimeout(BitHealthCheckPolicyName);

        healthChecks.MapHealthChecks(BitHealthEndpointPath);
        healthChecks.MapHealthChecks(BitAlivenessEndpointPath, new()
        {
            Predicate = static r => r.Tags.Contains("live")
        });
    }
}
