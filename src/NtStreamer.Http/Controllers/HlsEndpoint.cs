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
using NtStreamer.Delivery.Common.Selection;
using NtStreamer.Delivery.Hls;

namespace NtStreamer.Http.Controllers;

internal static class HlsEndpoint
{
    private sealed record PackagerLease(HlsStreamPackager Packager, TtlClientSession? Client);

    private static readonly TimeSpan ProducerWaitTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ReadyTimeout = TimeSpan.FromSeconds(10);
    private const string PlaylistContentType = "application/vnd.apple.mpegurl; charset=utf-8";

    internal static IEndpointRouteBuilder MapHls(this IEndpointRouteBuilder builder)
    {
        builder.MapMethods("/hls/{path}/master.m3u8", new[] { "GET", "HEAD" }, HandleMasterAsync);
        builder.MapMethods("/hls/{path}/{variant}/media.m3u8",
            new[] { "GET", "HEAD" }, HandleMediaPlaylistAsync);
        builder.MapMethods("/hls/{path}/{variant}/init/{presentationId}",
            new[] { "GET", "HEAD" }, HandleInitAsync);
        builder.MapMethods("/hls/{path}/{variant}/segments/{presentationId}/{number:long}.m4s",
            new[] { "GET", "HEAD" }, HandleSegmentAsync);
        return builder;
    }

    private static async Task HandleMasterAsync(
        HttpContext context,
        string path,
        IChannelRegistry channelRegistry,
        HlsStreamRegistry hlsRegistry,
        IHostApplicationLifetime lifetime,
        ILoggerFactory loggerFactory)
    {
        using var shutdownCts = CancellationTokenSource.CreateLinkedTokenSource(
            context.RequestAborted, lifetime.ApplicationStopping);
        var decodedPath = WebUtility.UrlDecode(path);
        var logger = loggerFactory.CreateLogger("NtStreamer.Http.HlsEndpoint");
        var lease = await AcquirePackagerAsync(
            context, decodedPath, channelRegistry, hlsRegistry, shutdownCts.Token, logger);
        if (lease is null)
            return;

        HlsPresentationSnapshot? snapshot;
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
            await WriteNotReadyAsync(context, shutdownCts.Token);
            return;
        }

        await WritePlaylistAsync(context, snapshot.MasterPlaylistUtf8, lease.Client, shutdownCts.Token);
    }

    private static async Task HandleMediaPlaylistAsync(
        HttpContext context,
        string path,
        string variant,
        IChannelRegistry channelRegistry,
        HlsStreamRegistry hlsRegistry,
        IHostApplicationLifetime lifetime,
        ILoggerFactory loggerFactory)
    {
        using var shutdownCts = CancellationTokenSource.CreateLinkedTokenSource(
            context.RequestAborted, lifetime.ApplicationStopping);
        var decodedPath = WebUtility.UrlDecode(path);
        var logger = loggerFactory.CreateLogger("NtStreamer.Http.HlsEndpoint");
        var lease = await AcquirePackagerAsync(
            context, decodedPath, channelRegistry, hlsRegistry, shutdownCts.Token, logger);
        if (lease is null)
            return;

        HlsPresentationSnapshot? snapshot;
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
            await WriteNotReadyAsync(context, shutdownCts.Token);
            return;
        }
        if (!snapshot.TryGetVariant(variant, out var variantSnapshot) || variantSnapshot is null)
        {
            SetCors(context.Response);
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        await WritePlaylistAsync(context, variantSnapshot.MediaPlaylistUtf8, lease.Client, shutdownCts.Token);
    }

    private static async Task HandleInitAsync(
        HttpContext context,
        string path,
        string variant,
        string presentationId,
        IChannelRegistry channelRegistry,
        HlsStreamRegistry hlsRegistry,
        IHostApplicationLifetime lifetime,
        ILoggerFactory loggerFactory)
    {
        using var shutdownCts = CancellationTokenSource.CreateLinkedTokenSource(
            context.RequestAborted, lifetime.ApplicationStopping);
        var decodedPath = WebUtility.UrlDecode(path);
        var logger = loggerFactory.CreateLogger("NtStreamer.Http.HlsEndpoint");
        var lease = await AcquirePackagerAsync(
            context, decodedPath, channelRegistry, hlsRegistry, shutdownCts.Token, logger);
        if (lease is null)
            return;

        var snapshot = lease.Packager.CurrentSnapshot;
        if (snapshot is null || !snapshot.TryGetVariant(variant, out var variantSnapshot) ||
            variantSnapshot is null)
        {
            SetCors(context.Response);
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        if (!snapshot.TryAcquireInit(presentationId, variant, out var segment) || segment is null)
        {
            SetNotFound(context.Response);
            return;
        }

        try
        {
            await WriteSegmentAsync(
                context, variantSnapshot.ContentType, segment, lease.Client, shutdownCts.Token);
        }
        finally
        {
            segment.Release();
        }
    }

    private static async Task HandleSegmentAsync(
        HttpContext context,
        string path,
        string variant,
        string presentationId,
        long number,
        IChannelRegistry channelRegistry,
        HlsStreamRegistry hlsRegistry,
        IHostApplicationLifetime lifetime,
        ILoggerFactory loggerFactory)
    {
        using var shutdownCts = CancellationTokenSource.CreateLinkedTokenSource(
            context.RequestAborted, lifetime.ApplicationStopping);
        var decodedPath = WebUtility.UrlDecode(path);
        var logger = loggerFactory.CreateLogger("NtStreamer.Http.HlsEndpoint");
        var lease = await AcquirePackagerAsync(
            context, decodedPath, channelRegistry, hlsRegistry, shutdownCts.Token, logger);
        if (lease is null)
            return;

        var snapshot = lease.Packager.CurrentSnapshot;
        if (snapshot is null || !snapshot.TryGetVariant(variant, out var variantSnapshot) ||
            variantSnapshot is null)
        {
            SetCors(context.Response);
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        if (!snapshot.TryAcquireSegment(presentationId, variant, number, out var segment) ||
            segment is null)
        {
            SetNotFound(context.Response);
            return;
        }

        try
        {
            await WriteSegmentAsync(
                context, variantSnapshot.ContentType, segment, lease.Client, shutdownCts.Token);
        }
        finally
        {
            segment.Release();
        }
    }

    private static async Task WritePlaylistAsync(
        HttpContext context,
        byte[] data,
        TtlClientSession? client,
        CancellationToken cancellationToken)
    {
        SetCors(context.Response);
        context.Response.ContentType = PlaylistContentType;
        context.Response.Headers.CacheControl = "no-cache, no-store, must-revalidate";
        context.Response.ContentLength = data.Length;
        if (HttpMethods.IsHead(context.Request.Method))
            return;

        try
        {
            await context.Response.Body.WriteAsync(data, cancellationToken);
            client?.ReportSent(data.Length);
        }
        catch (OperationCanceledException)
        {
        }
    }

    private static async Task WriteSegmentAsync(
        HttpContext context,
        string contentType,
        HlsSegment segment,
        TtlClientSession? client,
        CancellationToken cancellationToken)
    {
        var data = segment.Data;
        SetCors(context.Response);
        context.Response.ContentType = contentType;
        context.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
        context.Response.ContentLength = data.Length;
        if (HttpMethods.IsHead(context.Request.Method))
            return;

        try
        {
            await context.Response.Body.WriteAsync(data, cancellationToken);
            client?.ReportSent(data.Length);
        }
        catch (OperationCanceledException)
        {
        }
    }

    private static async Task WriteNotReadyAsync(HttpContext context, CancellationToken cancellationToken)
    {
        SetCors(context.Response);
        context.Response.Headers.RetryAfter = "1";
        context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        context.Response.ContentType = "text/plain; charset=utf-8";
        if (!HttpMethods.IsHead(context.Request.Method))
            await context.Response.WriteAsync("HLS stream is not ready.", cancellationToken);
    }

    private static async Task<PackagerLease?> AcquirePackagerAsync(
        HttpContext context,
        string path,
        IChannelRegistry channelRegistry,
        HlsStreamRegistry hlsRegistry,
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

        if (Fmp4TrackSelection.Select(channel).Count == 0)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return null;
        }

        var packager = hlsRegistry.Acquire(channel);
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

    private static void SetNotFound(HttpResponse response)
    {
        SetCors(response);
        response.StatusCode = StatusCodes.Status404NotFound;
        response.Headers.CacheControl = "no-store";
    }

    private static void SetCors(HttpResponse response) =>
        response.Headers.AccessControlAllowOrigin = "*";
}
