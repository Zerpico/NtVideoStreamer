using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Asp.Versioning;
using Asp.Versioning.Builder;
using Microsoft.AspNetCore.Routing;
using Asp.Versioning.ApiExplorer;
using Microsoft.Extensions.Options;
using NtStreamer.Http.Swagger;
using Swashbuckle.AspNetCore.SwaggerGen;
using Microsoft.AspNetCore.HttpLogging;
using Microsoft.AspNetCore.Authentication;
using NtStreamer.Http.Authentication;

namespace NtStreamer.Http;

public static class WebServerBuilderExtensions
{
    private const string BIT_HealthEndpointPath = "/health";
    private const string BIT_AlivenessEndpointPath = "/alive";
    private const string BIT_HealthCheckPolicyName = "HealthChecks";
    private static readonly ApiVersion ApiVersion1 = new(1);
    private static readonly ApiVersion ApiVersion2 = new(2);
    private static ApiVersionSet? ApiVersionSet;

    public static IHostBuilder UseHttpServer(this IHostBuilder builder)
    {
        return builder
            .ConfigureServices(ConfigureServices)
            .ConfigureSlimWebHost(b =>
            {
                b.Configure(Configure);
                b.UseKestrel((_, d) => d.ListenAnyIP(8000));
            }, _ => { });
    }

    private static void ConfigureServices(this IServiceCollection services)
    {
        services.AddProblemDetails();
        services.AddEndpointsApiExplorer();
        services.AddAntiforgery();
        services.AddAuthentication("BasicAuthentication")
                .AddScheme<AuthenticationSchemeOptions, BasicAuthenticationHandler>("BasicAuthentication", null);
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

        //Добавляем поддержку версионирования
        services.AddApiVersioning(options =>
            {
                options.DefaultApiVersion = ApiVersion1;
                options.ReportApiVersions = true;
                options.AssumeDefaultVersionWhenUnspecified = true;
                options.ApiVersionReader = new UrlSegmentApiVersionReader();
            })
            .AddApiExplorer(options =>
            {
                options.GroupNameFormat = "'v'V";
                options.SubstituteApiVersionInUrl = true;
                options.DefaultApiVersion = ApiVersion1;
            })
            .EnableApiVersionBinding();

        services.Configure<HttpLoggingOptions>(options =>
        {
            options.LoggingFields = HttpLoggingFields.All;
            //  No need to filter here, the interceptor will handle that.
        });

        services.AddTransient<IConfigureOptions<SwaggerGenOptions>, ConfigureSwaggerOptions>();
        services.AddSwaggerGen(options =>
        {
            options.UseOneOfForPolymorphism();
            options.AddBasic();
            options.OperationFilter<SwaggerDefaultValues>();
        });
    }

    private static void Configure(WebHostBuilderContext env, IApplicationBuilder app)
    {
        if (env.HostingEnvironment.IsDevelopment())
        {
            app.UseDeveloperExceptionPage();

            var versionProvider = app.ApplicationServices.GetRequiredService<IApiVersionDescriptionProvider>();
            app.UseSwagger();
            app.UseSwaggerUI(options =>
            {
                options.ConfigObject.AdditionalItems.Add("syntaxHighlight", false);
                var descriptions = versionProvider.ApiVersionDescriptions;
                // Build a swagger endpoint for each discovered API version
                foreach (var description in descriptions)
                {
                    var url = $"/swagger/{description.GroupName}/swagger.json";
                    var name = description.GroupName.ToUpperInvariant();
                    options.SwaggerEndpoint(url, name);
                }
            });
        }
        else
        {
            app.UseExceptionHandler("/Error");
            app.UseHsts();
        }

        app.UseRouting();
        app.UseAntiforgery();
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseEndpoints(endpoints =>
        {
            ApiVersionSet = endpoints.NewApiVersionSet()
                .HasApiVersion(ApiVersion1)
                .HasApiVersion(ApiVersion2)
                .ReportApiVersions()
                .Build();

            endpoints.AddHealthChecks();
            endpoints.MapMinimalEndpoints(ApiVersionSet);
        });
    }


    private static void AddHealthChecks(this IEndpointRouteBuilder builder)
    {
        var healthChecks = builder.MapGroup("");

        healthChecks
            .CacheOutput(BIT_HealthCheckPolicyName)
            .WithRequestTimeout(BIT_HealthCheckPolicyName);

        healthChecks.MapHealthChecks(BIT_HealthEndpointPath);
        healthChecks.MapHealthChecks(BIT_AlivenessEndpointPath, new()
        {
            Predicate = static r => r.Tags.Contains("live")
        });
    }
}