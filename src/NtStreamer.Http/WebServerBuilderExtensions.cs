using Asp.Versioning;
using Asp.Versioning.ApiExplorer;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.HttpLogging;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NtStreamer.Core.Configuration;
using NtStreamer.Http.Authentication;
using NtStreamer.Http.Swagger;
using Swashbuckle.AspNetCore.SwaggerGen;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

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

    public static IHostBuilder UseHttpServer(this IHostBuilder builder)
    {
        return builder
            .ConfigureServices(ConfigureServices);
    }

    private static void ConfigureServices(this IServiceCollection services)
    {
        services.Configure<KestrelServerOptions>(opt =>
        {
            var myConfigOptions = opt.ApplicationServices.GetService<IOptions<ServerConfig>>();
            int port = myConfigOptions?.Value.HttpPort ?? 0;
            opt.Listen(GetPhysicalIpAddress(), port > 0 ? port : 5000);
            opt.Listen(IPAddress.Loopback, port > 0 ? port : 5000);
        });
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
                options.DefaultApiVersion = new ApiVersion(1);
                options.ReportApiVersions = true;
                options.AssumeDefaultVersionWhenUnspecified = true;
                options.ApiVersionReader = new UrlSegmentApiVersionReader();
            })
            .AddApiExplorer(options =>
            {
                options.GroupNameFormat = "'v'V";
                options.SubstituteApiVersionInUrl = true;
                options.DefaultApiVersion = new ApiVersion(1);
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

    public static WebApplication ConfigureHttp(this WebApplication app)
    {
        if (app.Environment.IsDevelopment())
        {
            app.UseDeveloperExceptionPage();

            var versionProvider = app.Services.GetRequiredService<IApiVersionDescriptionProvider>();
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
            var apiVersionSet = endpoints.NewApiVersionSet()
                .HasApiVersion(new ApiVersion(1))
                .HasApiVersion(new ApiVersion(2))
                .ReportApiVersions()
                .Build();

            endpoints.AddHealthChecks();
            endpoints.MapMinimalEndpoints(apiVersionSet);
        });
        return app;
    }
    private static void ConfigureHttp(WebHostBuilderContext env, IApplicationBuilder app)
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
            var apiVersionSet = endpoints.NewApiVersionSet()
                .HasApiVersion(new ApiVersion(1))
                .HasApiVersion(new ApiVersion(2))
                .ReportApiVersions()
                .Build();

            endpoints.AddHealthChecks();
            endpoints.MapMinimalEndpoints(apiVersionSet);
        });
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