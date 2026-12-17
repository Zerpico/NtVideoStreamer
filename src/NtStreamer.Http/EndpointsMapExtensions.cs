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
        builder.MapSystemMetrics(versionSet);
        builder.MapStorage(versionSet);
        builder.MapDevices(versionSet);
        builder.MapMse();
        builder.MapDash();
        builder.MapHls();
    }
}

