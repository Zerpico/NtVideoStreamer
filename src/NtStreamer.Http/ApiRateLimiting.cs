using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using NtStreamer.Http.Infrastructure;
using NtStreamer.SDK.Problems;

namespace NtStreamer.Http;

/// <summary>
/// Лимит частоты запросов к HTTP API (<c>/api/...</c>) с одного клиента. Срабатывает по пути запроса,
/// а не по маршрутам, поэтому маппинг эндпоинтов не меняется. Видеопотоки, SignalR и статика под него
/// не попадают: веб-клиент при загрузке тянет десятки файлов, а поток - это одно долгое соединение.
/// </summary>
internal static class ApiRateLimiting
{
    private const string ApiPathPrefix = "/api";

    /// <summary> Сколько запросов можно сделать разом </summary>
    internal const int DefaultBurstLimit = 100;

    /// <summary> Средняя частота запросов в секунду </summary>
    internal const int DefaultRequestsPerSecond = 50;

    private static readonly TimeSpan ReplenishmentPeriod = TimeSpan.FromSeconds(1);

    public static IServiceCollection AddApiRateLimiting(this IServiceCollection services,
        int burstLimit = DefaultBurstLimit, int requestsPerSecond = DefaultRequestsPerSecond)
    {
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = OnRejected;
            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
                context.Request.Path.StartsWithSegments(ApiPathPrefix, StringComparison.OrdinalIgnoreCase)
                    ? RateLimitPartition.GetTokenBucketLimiter(ClientKey(context.Connection.RemoteIpAddress), _ =>
                        new TokenBucketRateLimiterOptions
                        {
                            TokenLimit = burstLimit,
                            TokensPerPeriod = requestsPerSecond,
                            ReplenishmentPeriod = ReplenishmentPeriod,
                            QueueLimit = 0,
                            AutoReplenishment = true
                        })
                    : RateLimitPartition.GetNoLimiter(""));
        });
        return services;
    }

    /// <summary>
    /// Ключ клиента: IPv4 - адрес целиком, IPv6 - префикс /64. Провайдер выдаёт абоненту целую
    /// подсеть /64, и по полному адресу лимит обходится сменой адреса внутри неё.
    /// </summary>
    internal static string ClientKey(IPAddress? address)
    {
        if (address is null)
        {
            return "unknown";
        }

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (address.AddressFamily != AddressFamily.InterNetworkV6 || IPAddress.IsLoopback(address))
        {
            return address.ToString();
        }

        Span<byte> bytes = stackalloc byte[16];
        address.TryWriteBytes(bytes, out _);
        bytes[8..].Clear();
        return new IPAddress(bytes).ToString() + "/64";
    }

    private static async ValueTask OnRejected(OnRejectedContext context, CancellationToken cancellationToken)
    {
        var http = context.HttpContext;
        var retryAfter = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out TimeSpan wait)
            ? Math.Max(1, (int)Math.Ceiling(wait.TotalSeconds))
            : 1;
        http.Response.Headers.RetryAfter = retryAfter.ToString(CultureInfo.InvariantCulture);

        var problems = http.RequestServices.GetService<IProblemDetailsService>();
        var problem = ApiProblems.Create(
            http,
            StatusCodes.Status429TooManyRequests,
            ApiProblemCodes.RateLimited,
            "Слишком много запросов",
            $"Слишком много запросов. Повторите через {retryAfter} с.");

        if (problems is null || !await problems.TryWriteAsync(new ProblemDetailsContext { HttpContext = http, ProblemDetails = problem }))
        {
            await http.Response.WriteAsync(problem.Detail ?? "Слишком много запросов.", cancellationToken);
        }
    }
}
