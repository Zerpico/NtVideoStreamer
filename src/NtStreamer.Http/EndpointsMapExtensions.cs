using Asp.Versioning.Builder;
using Microsoft.AspNetCore.Routing;
using NtStreamer.Http.Controllers;

namespace NtStreamer.Http;

internal static class EndpointsMapExtensions
{
    internal static void MapMinimalEndpoints(this IEndpointRouteBuilder builder, ApiVersionSet versionSet)
    {
        builder.MapServerInfo(versionSet);
        builder.MapChannels(versionSet);
        builder.MapMetrics(versionSet);
#pragma warning disable CS0618 // Устаревший endpoint оставлен для обратной совместимости.
        builder.MapSystemMetrics(versionSet);
#pragma warning restore CS0618
        builder.MapStorage(versionSet);
        builder.MapDevices(versionSet);
        builder.MapMse();
        builder.MapDash();
        builder.MapHls();
    }
}

