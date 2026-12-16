using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NtStreamer.Application.Delivery;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Models.Delivery;
using NtStreamer.Delivery.Common.Clients;
using NtStreamer.Delivery.Dash;

namespace NtStreamer.Http.Controllers;

internal static class DashEndpoint
{
    private sealed record PackagerLease(DashStreamPackager Packager, TtlClientSession? Client);

    private static readonly TimeSpan ProducerWaitTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ReadyTimeout = TimeSpan.FromSeconds(10);

    internal static IEndpointRouteBuilder MapDash(this IEndpointRouteBuilder builder)
    {
        builder.MapMethods("/dash/{path}/manifest.mpd", new[] { "GET", "HEAD" }, HandleManifestAsync);
        builder.MapMethods("/dash/{path}/init/{representation}/{presentationId}",
            new[] { "GET", "HEAD" }, HandleInitAsync);
        builder.MapMethods("/dash/{path}/segments/{representation}/{presentationId}/{number:long}.m4s",
            new[] { "GET", "HEAD" }, HandleSegmentAsync);
        return builder;
    }

    private static async Task HandleManifestAsync(
        HttpContext context,
        string path,
        IChannelRegistry channelRegistry,
        DashStreamRegistry dashRegistry,
        IHostApplicationLifetime lifetime,
        ILoggerFactory loggerFactory)
    {
        using var shutdownCts = CancellationTokenSource.CreateLinkedTokenSource(
            context.RequestAborted, lifetime.ApplicationStopping);
        var decodedPath = WebUtility.UrlDecode(path);
        var logger = loggerFactory.CreateLogger("NtStreamer.Http.DashEndpoint");

        var lease = await AcquirePackagerAsync(
            context, decodedPath, channelRegistry, dashRegistry, shutdownCts.Token, logger);
        if (lease is null)
            return;

        DashPresentationSnapshot? snapshot;
        try
        {
            snapshot = await lease.Packager.WaitForReadyAsync(ReadyTimeout, shutdownCts.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        if (snapshot is null)
        {
            SetCors(context.Response);
            context.Response.Headers.RetryAfter = "1";
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            context.Response.ContentType = "text/plain; charset=utf-8";
            if (!HttpMethods.IsHead(context.Request.Method))
                await context.Response.WriteAsync("DASH stream is not ready.", shutdownCts.Token);
            return;
        }

        var data = snapshot.ManifestUtf8;
        SetCors(context.Response);
        context.Response.ContentType = "application/dash+xml; charset=utf-8";
        context.Response.Headers.CacheControl = "no-cache, no-store, must-revalidate";
        context.Response.ContentLength = data.Length;
        if (!HttpMethods.IsHead(context.Request.Method))
        {
            try
            {
                await context.Response.Body.WriteAsync(data, shutdownCts.Token);
                lease.Client?.ReportSent(data.Length);
            }
            catch (OperationCanceledException)
            {
            }
        }
    }

    private static async Task HandleInitAsync(
        HttpContext context,
        string path,
        string representation,
        string presentationId,
        IChannelRegistry channelRegistry,
        DashStreamRegistry dashRegistry,
        IHostApplicationLifetime lifetime,
        ILoggerFactory loggerFactory)
    {
        await HandleSegmentCoreAsync(
            context, path, representation, presentationId, number: null,
            channelRegistry, dashRegistry, lifetime, loggerFactory);
    }

    private static async Task HandleSegmentAsync(
        HttpContext context,
        string path,
        string representation,
        string presentationId,
        long number,
        IChannelRegistry channelRegistry,
        DashStreamRegistry dashRegistry,
        IHostApplicationLifetime lifetime,
        ILoggerFactory loggerFactory)
    {
        await HandleSegmentCoreAsync(
            context, path, representation, presentationId, number,
            channelRegistry, dashRegistry, lifetime, loggerFactory);
    }

    private static async Task HandleSegmentCoreAsync(
        HttpContext context,
        string path,
        string representation,
        string presentationId,
        long? number,
        IChannelRegistry channelRegistry,
        DashStreamRegistry dashRegistry,
        IHostApplicationLifetime lifetime,
        ILoggerFactory loggerFactory)
    {
        using var shutdownCts = CancellationTokenSource.CreateLinkedTokenSource(
            context.RequestAborted, lifetime.ApplicationStopping);
        var decodedPath = WebUtility.UrlDecode(path);
        var logger = loggerFactory.CreateLogger("NtStreamer.Http.DashEndpoint");

        var lease = await AcquirePackagerAsync(
            context, decodedPath, channelRegistry, dashRegistry, shutdownCts.Token, logger);
        if (lease is null)
            return;

        var snapshot = lease.Packager.CurrentSnapshot;
        if (snapshot is null)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        DashSegment? segment;
        var acquired = number is { } segmentNumber
            ? snapshot.TryAcquireSegment(presentationId, representation, segmentNumber, out segment)
            : snapshot.TryAcquireInit(presentationId, representation, out segment);
        if (!acquired || segment is null)
        {
            SetCors(context.Response);
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            context.Response.Headers.CacheControl = "no-store";
            return;
        }

        try
        {
            var data = segment.Data;
            SetCors(context.Response);
            context.Response.ContentType = representation == "audio" ? "audio/mp4" : "video/mp4";
            context.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
            context.Response.ContentLength = data.Length;
            if (!HttpMethods.IsHead(context.Request.Method))
            {
                try
                {
                    await context.Response.Body.WriteAsync(data, shutdownCts.Token);
                    lease.Client?.ReportSent(data.Length);
                }
                catch (OperationCanceledException)
                {
                }
            }
        }
        finally
        {
            segment.Release();
        }
    }

    private static async Task<PackagerLease?> AcquirePackagerAsync(
        HttpContext context,
        string path,
        IChannelRegistry channelRegistry,
        DashStreamRegistry dashRegistry,
        CancellationToken cancellationToken,
        ILogger logger)
    {
        IMediaChannel channel;
        try
        {
            channel = await channelRegistry.WaitForProducerAsync(path, ProducerWaitTimeout, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return null;
        }
        catch (InvalidOperationException)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return null;
        }

        if (DashTrackSelection.Select(channel).Count == 0)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return null;
        }

        var packager = dashRegistry.Acquire(channel);
        if (packager is null)
        {
            SetCors(context.Response);
            context.Response.Headers.RetryAfter = "1";
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            context.Response.ContentType = "text/plain; charset=utf-8";
            return null;
        }

        packager.Touch();
        var remoteAddress = context.Connection.RemoteIpAddress?.ToString();
        var remoteEndPoint = context.Connection.RemoteIpAddress is { } ip
            ? $"{ip}:{context.Connection.RemotePort}"
            : "unknown";
        var client = packager.TouchClient(
            remoteAddress,
            context.Request.Headers.UserAgent.ToString(),
            remoteEndPoint);
        return new PackagerLease(packager, client);
    }

    private static void SetCors(HttpResponse response) =>
        response.Headers.AccessControlAllowOrigin = "*";
}
