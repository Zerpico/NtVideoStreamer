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
            Version = GetVersion(),
            BuildTime = GetBuildTime(),
            CommitHash = GetCommitHash(),
            CommitBranch = GetCommitBranch(),
        };
        return Task.FromResult(Results.Ok(serverInfo));
    }

    public static string GetBuildTime() => BuildInfo.BuildTimestamp;
    public static string GetVersion() => BuildInfo.Version;
    public static string GetCommitHash() => BuildInfo.CommitHash;
    public static string GetCommitBranch() => BuildInfo.CommitBranch;

    public static class BuildInfo
    {
        private static readonly Lazy<Dictionary<string, string?>> Metadata =
            new(
                () =>
                {
                    var assembly = Assembly.GetEntryAssembly();
                    var result = assembly?
                        .GetCustomAttributes<AssemblyMetadataAttribute>()
                        .ToDictionary(x => x.Key, x => x.Value) ?? new Dictionary<string, string?>();

                    var version = assembly?.GetCustomAttributes<AssemblyFileVersionAttribute>().FirstOrDefault();
                    result.Add("AssemblyFileVersion", version?.Version ?? "0.0.0.0");
                    return result;
                });

        public static string Get(string key)
        {
            var result = Metadata.Value.GetValueOrDefault(key, "unknown");
            return string.IsNullOrEmpty(result) ? "unknown" : result;
        }

        // Удобные свойства
        public static string CommitHash => Get("CommitHash");
        public static string CommitBranch => Get("CommitBranch");
        public static string BuildTimestamp => Get("BuildTimestamp");
        public static string Version => Get("AssemblyFileVersion");
    }
}