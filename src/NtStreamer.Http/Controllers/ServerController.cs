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

        serverInfoV1.MapGet("/", GetServerInfo).Produces<ServerInfo>().AllowAnonymous();
        return builder;
    }

    private static Task<IResult> GetServerInfo(CancellationToken cancellationToken)
    {
        var serverInfo = new ServerInfo
        {
            Version = GetVersion() ?? "0.0.0.0",
            BuildTime = GetBuildTime()
        };
        return Task.FromResult(Results.Ok(serverInfo));
    }

    public static string GetBuildTime() => BuildInfo.BuildTimestamp;
    public static string? GetVersion()
    {
        try
        {
            return BuildInfo.Version;
            /*
            var assembly = Assembly.GetExecutingAssembly();
            var commit = assembly.GetCustomAttribute<AssemblyMetadataAttribute>();
            var entryAssembly = Assembly.GetEntryAssembly() ??
                                throw new InvalidOperationException("Невозможно получить сборку приложения.");
            var informationalVersion = entryAssembly.GetCustomAttribute<AssemblyVersionAttribute>();
            return informationalVersion != null
                ? informationalVersion.Version
                : System.Diagnostics.FileVersionInfo.GetVersionInfo(entryAssembly.Location).ProductVersion;
                */

        }
        catch (Exception)
        {
            return null;
        }
    }

    public static class BuildInfo
    {
        private static readonly Lazy<AssemblyMetadataAttribute[]> _metadata =
            new Lazy<AssemblyMetadataAttribute[]>(
                () => Assembly.GetEntryAssembly()?
                    .GetCustomAttributes<AssemblyMetadataAttribute>()
                    .ToArray() ?? [])
                    // .Union(Assembly.GetEntryAssembly()?.GetCustomAttributes<AssemblyFileVersionAttribute>()
                    ;

        public static string? Get(string key)
        {
            return _metadata.Value
                .FirstOrDefault(x => x.Key == key)
                ?.Value;
        }

        // Удобные свойства
        public static string CommitHash => Get("CommitHash") ?? "unknown";
        public static string BuildTimestamp => Get("BuildTimestamp") ?? "unknown";
        public static string Version => Get("ApplicationVersion") ?? "unknown";
    }
}