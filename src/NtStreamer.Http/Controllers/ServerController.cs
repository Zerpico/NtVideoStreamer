using Asp.Versioning.Builder;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NtStreamer.Application.Configuration;
using NtStreamer.Core.Configuration;
using NtStreamer.Http.Services;
using NtStreamer.Http.Validation;
using NtStreamer.Http.Validation.Server;
using NtStreamer.SDK.Models;
using NtStreamer.SDK.Models.Requests;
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

        serverInfoV1.MapGet("/", GetServerInfo).Produces<ServerInfoResponse>().AllowAnonymous()
            .RequireCors(WebServerBuilderExtensions.ServerInfoCorsPolicy);
        serverInfoV1.MapGet("/endpoints", GetEndpoints).Produces<ServerEndpointsResponse>().AllowAnonymous();
        serverInfoV1.MapPost("/endpoints", ChangeEndpoints).Produces<ServerEndpointsResponse>(200).Produces(400).AllowAnonymous()
            .WithValidation<ServerEndpointsValidation>();
        return builder;
    }

    private static async Task<IResult> ChangeEndpoints([FromServices] IAppConfigurationProvider<ServerConfig> configProvider,
        [FromServices] IHostApplicationLifetime lifetime,
        [FromServices] ILoggerFactory loggerFactory,
        HttpContext httpContext,
        ServerEndpointsRequest request, CancellationToken ct)
    {
        var protocols = request.Protocols;
        var current = configProvider.Current;
        current.Http = new HttpConfig
        {
            Port = protocols.FirstOrDefault(p => p.Name == StreamTransport.Http)?.Port ?? current.Http.Port,
            LogLevel = current.Http.LogLevel
        };
        current.Rtsp = new RtspConfig
        {
            Port = protocols.FirstOrDefault(p => p.Name == StreamTransport.Rtsp)?.Port ?? current.Rtsp.Port,
            LogLevel = current.Rtsp.LogLevel
        };
        current.Rtmp = new RtmpConfig
        {
            Port = protocols.FirstOrDefault(p => p.Name == StreamTransport.Rtmp)?.Port ?? current.Rtmp.Port,
            LogLevel = current.Rtmp.LogLevel
        };

        await configProvider.SaveAsync(current, ct);
        // Возвращаем 200 OK с объектом, а затем добавляем выключение через 1 секунду
        return Results.Ok(CreateEndpointsResponse(httpContext, configProvider.Current))
            .WithShutdown(lifetime, loggerFactory.CreateLogger("ServerEndpoints"));
    }

    /// <summary>
    /// Сетевые точки входа сервера: host и протоколы с портами. Клиент склеивает
    /// абсолютный адрес потока сам: {scheme}://{host}:{port} + path из /playback.
    /// Здесь же в дальнейшем появится изменение портов (PUT).
    /// </summary>
    private static Task<IResult> GetEndpoints(HttpContext httpContext, IAppConfigurationProvider<ServerConfig> configProvider)
    {
        // Не IOptions: тот регистрируется как снимок на старте и после сохранения врёт.
        ServerEndpointsResponse response = CreateEndpointsResponse(httpContext, configProvider.Current);
        return Task.FromResult(Results.Ok(response));
    }

    private static ServerEndpointsResponse CreateEndpointsResponse(HttpContext httpContext, ServerConfig server)
    {
        var externalBaseUrl = PublicBaseUrlResolver.Resolve(server.PublicBaseUrl, httpContext);
        // За TLS-терминацией (обратным прокси) запрос к самому серверу приходит по HTTP,
        // поэтому схему внешних ссылок берём из публичного URL.
        var isHttps = externalBaseUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
        var response = new ServerEndpointsResponse
        {
            ExternalBaseUrl = externalBaseUrl,
            Protocols =
            [
                new ServerProtocolResponse { Name = StreamTransport.Http, Scheme = isHttps ? "https" : "http", Port = server.Http.Port },
                // WebSocket работает поверх HTTP-слушателя: отдельного порта нет,
                // но схема зависит от того, опубликован ли сервер через HTTPS.
                new ServerProtocolResponse { Name = StreamTransport.Ws, Scheme = isHttps ? "wss" : "ws", Port = server.Http.Port },
                new ServerProtocolResponse { Name = StreamTransport.Rtsp, Scheme = "rtsp", Port = server.Rtsp.Port },
                new ServerProtocolResponse { Name = StreamTransport.Rtmp, Scheme = "rtmp", Port = server.Rtmp.Port },
            ]
        };
        return response;
    }

    private static Task<IResult> GetServerInfo(CancellationToken cancellationToken)
    {
        var serverInfo = new ServerInfoResponse
        {
            Version = ServerInfoBuilder.GetVersion(),
            BuildTime = ServerInfoBuilder.GetBuildTime(),
            CommitHash = ServerInfoBuilder.GetCommitHash(),
            CommitBranch = ServerInfoBuilder.GetCommitBranch(),
        };
        return Task.FromResult(Results.Ok(serverInfo));
    }
}

file static class ServerInfoBuilder
{
    public static string GetBuildTime() => BuildTimestamp;
    public static string GetVersion() => Version;
    public static string GetCommitHash() => CommitHash;
    public static string GetCommitBranch() => CommitBranch;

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

internal sealed class ShutdownResult(IResult innerResult, IHostApplicationLifetime applicationLifetime, ILogger logger, TimeSpan delay) : IResult
{
    public async Task ExecuteAsync(HttpContext httpContext)
    {
        // cначала выполняем внутренний результат (записываем JSON, статус-код и т.д. в ответ)
        await innerResult.ExecuteAsync(httpContext).ConfigureAwait(false);

        // потом запускаем задачу выключения, чтобы не блокировать возврат ответа
        _ = ShutdownAfterDelayAsync();
    }

    private async Task ShutdownAfterDelayAsync()
    {
        try
        {
            await Task.Delay(delay).ConfigureAwait(false);
            applicationLifetime.StopApplication();
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Deferred service shutdown failed");
        }
    }
}

file static class ResultExtensions
{
    public static IResult WithShutdown(
        this IResult result,
        IHostApplicationLifetime lifetime,
        ILogger logger,
        TimeSpan? delay = null)
    {
        return new ShutdownResult(result, lifetime, logger, delay ?? TimeSpan.FromSeconds(1));
    }
}
