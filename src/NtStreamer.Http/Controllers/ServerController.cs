using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using NtStreamer.Http.Responses;
using System.Reflection;

namespace NtStreamer.Http.Controllers;

internal static class ServerEndpoint
{
    internal static IEndpointRouteBuilder MapServerInfo(this IEndpointRouteBuilder builder)
    {
        var serverInfo = builder.NewVersionedApi("ServerInfo");
        var serverInfov1 = serverInfo.MapGroup("api/v{version:apiVersion}/server").HasApiVersion(1.0);
        serverInfov1.MapGet("/", GetServerInfo).Produces<ServerInfo>();//.RequireAuthorization();

        return builder;
    }

    private static Task<IResult> GetServerInfo(CancellationToken cancellationToken)
    {
        var entryAssembly = Assembly.GetEntryAssembly();

        var serverInfo = new ServerInfo
        {
            Version = GetVersion(entryAssembly) ?? "0.0.0.0"
        };
        return Task.FromResult(Results.Ok(serverInfo));
    }

    private static string? GetVersion(Assembly? assembly) =>
        assembly?.GetName().Version?.ToString();
}