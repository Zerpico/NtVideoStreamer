using Asp.Versioning.Builder;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;
using NtStreamer.Core.Configuration;
using NtStreamer.Http.Services;
using NtStreamer.SDK.Models;
using NtStreamer.SDK.Models.Responses;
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

        serverInfoV1.MapGet("/", GetServerInfo).Produces<ServerInfoResponse>().AllowAnonymous();
        serverInfoV1.MapGet("/endpoints", GetEndpoints).Produces<ServerEndpointsResponse>().AllowAnonymous();
        return builder;
    }

    /// <summary>
    /// Сетевые точки входа сервера: host и протоколы с портами. Клиент склеивает
    /// абсолютный адрес потока сам: {scheme}://{host}:{port} + path из /playback.
    /// Здесь же в дальнейшем появится изменение портов (PUT).
    /// </summary>
    private static Task<IResult> GetEndpoints(
        PublicHostResolver hostResolver,
        IOptions<ServerConfig> config)
    {
        var server = config.Value;

        var response = new ServerEndpointsResponse
        {
            Host = hostResolver.ResolvePublicHost(),
            Protocols =
            [
                new ServerProtocolResponse { Name = StreamTransport.Http, Scheme = "http", Port = server.Http.Port },
                // WebSocket работает поверх HTTP-слушателя: отдельного порта нет,
                // но запись даём для единообразия с transport="ws" в /playback.
                new ServerProtocolResponse { Name = StreamTransport.Ws, Scheme = "ws", Port = server.Http.Port },
                new ServerProtocolResponse { Name = StreamTransport.Rtsp, Scheme = "rtsp", Port = server.Rtsp.Port },
            ]
        };

        return Task.FromResult(Results.Ok(response));
    }

    private static Task<IResult> GetServerInfo(CancellationToken cancellationToken)
    {
        var serverInfo = new ServerInfoResponse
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

        public static string CommitHash => Get("CommitHash");
        public static string CommitBranch => Get("CommitBranch");
        public static string BuildTimestamp => Get("BuildTimestamp");
        public static string Version => Get("AssemblyFileVersion");
    }
}
