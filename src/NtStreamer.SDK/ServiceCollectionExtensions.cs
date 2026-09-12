using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using NtStreamer.SDK.Serialization;

namespace NtStreamer.SDK;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddNtStreamerClient(this IServiceCollection services, string baseUrl)
    {
        services.AddHttpClient<INtStreamerClient, NtStreamerClient>(client =>
        {
            client.BaseAddress = new Uri(baseUrl);
        });
        services.Configure<JsonSerializerOptions>(NtStreamerJsonOptions.Configure);
        return services;
    }

    public static IServiceCollection AddNtStreamerClient(this IServiceCollection services, Uri baseUri)
    {
        services.AddHttpClient<INtStreamerClient, NtStreamerClient>(client =>
        {
            client.BaseAddress = baseUri;
        });
        services.Configure<JsonSerializerOptions>(NtStreamerJsonOptions.Configure);
        return services;
    }
}
