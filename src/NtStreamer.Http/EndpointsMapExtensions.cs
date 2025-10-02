using Microsoft.AspNetCore.Routing;
using NtStreamer.Http.Controllers;

namespace NtStreamer.Http;

internal static class EndpointsMapExtensions
{
    internal static void MapMinimalEndpoints(this IEndpointRouteBuilder builder)
    {
        builder.MapServerInfo();
    }
}

