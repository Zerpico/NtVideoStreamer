using Asp.Versioning;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NtStreamer.Core.Configuration;
using NtStreamer.Http.Errors;
using NtStreamer.Http.Infrastructure;
using NtStreamer.Http.Realtime;
using NtStreamer.Http.Services.Metrics;
using NtStreamer.Http.Swagger;
using NtStreamer.SDK.Problems;
using NtStreamer.SDK.Realtime;
using NtStreamer.SDK.Serialization;
using Swashbuckle.AspNetCore.SwaggerGen;
using System.Net;
using System.Text.Json;

namespace NtStreamer.Http;

public static class WebServerBuilderExtensions
{
    private const string BitHealthEndpointPath = "/health";
    private const string BitAlivenessEndpointPath = "/alive";
    private const string BitHealthCheckPolicyName = "HealthChecks";

    /// <summary>
    /// Server info is polled cross-origin after an HTTP port change: the page still lives on the old port,
    /// while the server already listens on the new one, so it is a different origin for the browser.
    /// </summary>
    internal const string ServerInfoCorsPolicy = "server-info";

    private const string ApiPathPrefix = "/api";
    private const string FrameworkPath = "/_framework";
    private const string ImmutableCacheControl = "public, max-age=31536000, immutable";
    private const string RevalidateCacheControl = "no-cache";

    public static WebApplicationBuilder UseHttpServer(this WebApplicationBuilder builder)
    {
        builder.Services.ConfigureServices();
        builder.WebHost.ConfigureKestrel((context, serverOptions) =>
        {
            var myConfigOptions = serverOptions.ApplicationServices.GetService<IOptions<ServerConfig>>();
            int port = myConfigOptions?.Value.Http?.Port ?? 0;

            var storage = myConfigOptions?.Value.Storage ?? new StorageConfig();
            serverOptions.Limits.MaxRequestBodySize = RequestBodyLimits.ForUploads(storage.EffectiveMaxUploadBytes);

            serverOptions.Listen(IPAddress.Any, port > 0 ? port : 5000);
        });
        return builder;
    }

    private static void ConfigureServices(this IServiceCollection services)
    {
        services.AddProblemDetails(options =>
        {
            options.CustomizeProblemDetails = ApiProblems.Customize;
        });
        services.AddExceptionHandler<ApiExceptionHandler>();
        services.AddAntiforgery();
        services.AddSingleton<SignalRConnectionRegistry>();
        services.AddSingleton<SignalRShutdownFilter>();
        services.AddSignalR(options => options.AddFilter<SignalRShutdownFilter>())
            .AddJsonProtocol(options => NtStreamerJsonOptions.Configure(options.PayloadSerializerOptions));
        services.AddHostedService<ChannelChangeNotifier>();
        services.AddSingleton<SystemMetricsSubscriptionRegistry>();
        services.AddSingleton<ChannelMetricsSubscriptionRegistry>();
        services.AddHostedService<SystemMetricsPublisher>();
        services.AddHostedService<ChannelMetricsPublisher>();
        /*
        services.AddAuthentication(opt =>
        {
            opt.DefaultAuthenticateScheme = BasicAuthenticationHandler.SchemeName;
            opt.DefaultChallengeScheme = BasicAuthenticationHandler.SchemeName;
        })
            .AddScheme<AuthenticationSchemeOptions, BasicAuthenticationHandler>(BasicAuthenticationHandler.SchemeName, null);
        services.AddAuthorization();
        */
        services.AddApiRateLimiting();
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
        {
            options.AddPolicy("wasm", policy => policy.WithOrigins("http://localhost:7255", "http://localhost:7256")
                .AllowAnyHeader()
                .AllowAnyMethod()
                .AllowCredentials()
            );
            options.AddPolicy(ServerInfoCorsPolicy, policy => policy.AllowAnyOrigin().WithMethods(HttpMethods.Get));
        });

        services.AddEndpointsApiExplorer();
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

        services.ConfigureHttpJsonOptions(options => NtStreamerJsonOptions.Configure(options.SerializerOptions));
        services.Configure<JsonOptions>(options => NtStreamerJsonOptions.Configure(options.JsonSerializerOptions));
        services.Configure<JsonSerializerOptions>(NtStreamerJsonOptions.Configure);

        services.AddTransient<IConfigureOptions<SwaggerGenOptions>, ConfigureSwaggerOptions>();
        services.AddSwaggerGen(options =>
        {
            options.UseOneOfForPolymorphism();
            options.AddBasic();
            options.AddJWT();
            options.OperationFilter<SwaggerDefaultValues>();
            options.DescribeAllParametersInCamelCase();
            options.SchemaFilter<SourceConfigSchemaFilter>();
        });
    }

    public static WebApplication ConfigureHttp(this WebApplication app)
    {
        // В Development страница разработчика остаётся внешним обработчиком для не-API ошибок,
        // а исключения API перехватывает ApiExceptionHandler и возвращает ProblemDetails.
        if (app.Environment.IsDevelopment())
            app.UseDeveloperExceptionPage();
        app.UseExceptionHandler();
        app.UseRouting();
        // Endpoint policies (RequireCors) work in any environment; the "wasm" dev server policy only in Development.
        if (app.Environment.IsDevelopment())
            app.UseCors("wasm");
        else
            app.UseCors();
        app.UseWebSockets();
        app.UseAntiforgery();
        app.UseRateLimiter();
        //app.UseAuthentication();
        //app.UseAuthorization();

        // v2 объявлена здесь, а не в отдельном наборе версий: запросы к необъявленной версии
        // упираются в запасной маршрут и превращаются в 404 - ровно то, по чему клиент отличает
        // «сервер не умеет страницы» от «страницы нет».
        var apiVersionSet = app.NewApiVersionSet()
               .HasApiVersion(new ApiVersion(1))
               .HasApiVersion(new ApiVersion(2))
               .ReportApiVersions()
               .Build();

        app.MapMinimalEndpoints(apiVersionSet);

        app.MapHub<ChannelsHub>(RealtimeRoutes.Channels);
        app.MapHub<MetricSystemHub>(RealtimeRoutes.MetricSystem);
        app.MapHub<MetricChannelsHub>(RealtimeRoutes.MetricChannels);

        if (app.Environment.IsDevelopment())
        {
            app.UseSwagger();
            app.UseSwaggerUI(options =>
            {
                options.ConfigObject.AdditionalItems.Add("syntaxHighlight", false);
                foreach (var description in app.DescribeApiVersions())
                {
                    var url = $"/swagger/{description.GroupName}/swagger.json";
                    var name = description.GroupName.ToUpperInvariant();
                    options.SwaggerEndpoint(url, name);
                }
            });
        }

        app.AddHealthChecks();

        // Unknown API routes answer 404 instead of the web client (index.html).
        // Registered API endpoints win: their literal and parameter segments take precedence over the catch-all.
        app.Map($"{ApiPathPrefix}/{{**path}}", static () =>
            ApiProblems.Problem(
                StatusCodes.Status404NotFound,
                ApiProblemCodes.RouteNotFound,
                "Метод API не найден",
                "Такого метода API нет на этом сервере. Возможно, клиент новее сервера."));

        app.UseDefaultFiles();
        app.UseStaticFiles(new StaticFileOptions
        {
            OnPrepareResponse = static ctx => SetStaticFileCaching(ctx.Context),
            ServeUnknownFileTypes = true
        });

        // Client-side routes of the web client (/channels/42); paths with a file extension stay 404.
        app.MapFallbackToFile("index.html", new StaticFileOptions
        {
            OnPrepareResponse = static ctx => ctx.Context.Response.Headers.CacheControl = RevalidateCacheControl
        });
        return app;
    }

    /// <summary>
    /// Files of the .NET WASM runtime (<c>_framework/</c>) have a content hash in their names, so a URL never gets
    /// other content: they are cached for good. Everything else (index.html, app.css, ...) keeps its URL between
    /// versions and is revalidated on each use (a cheap 304 by ETag), so an update of the server is picked up at once.
    /// </summary>
    private static void SetStaticFileCaching(HttpContext context)
    {
        var path = context.Request.Path;
        var isFingerprinted = path.StartsWithSegments(FrameworkPath) &&
                              !path.Value!.EndsWith(".map", StringComparison.OrdinalIgnoreCase);

        context.Response.Headers.CacheControl = isFingerprinted ? ImmutableCacheControl : RevalidateCacheControl;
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

/// <summary>
/// Kestrel-лимит тела запроса для загрузок: лимит хранилища плюс запас на multipart-обвязку.
/// Без явного значения Kestrel держит свой дефолт (30 МБ) и обрывает соединение до проверок хранилища.
/// </summary>
internal static class RequestBodyLimits
{
    private const long MultipartOverheadBytes = 1024 * 1024;

    public static long ForUploads(long maxUploadBytes) => maxUploadBytes + MultipartOverheadBytes;
}
