using Asp.Versioning.Builder;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using NtStreamer.Http.Responses;
using System.Reflection;

namespace NtStreamer.Http.Controllers;

internal static class ServerEndpoint
{
    internal static IEndpointRouteBuilder MapServerInfo(this IEndpointRouteBuilder builder, ApiVersionSet versionSet)
    {
        var serverInfoV1 = builder
           .MapGroup("/api/v{version:apiVersion}/server")
           .WithTags("ServerInfo")
           .WithApiVersionSet(versionSet)
           .MapToApiVersion(1);

        serverInfoV1.MapGet("/", GetServerInfo).Produces<ServerInfo>();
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