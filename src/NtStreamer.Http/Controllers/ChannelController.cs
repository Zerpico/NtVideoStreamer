using System.Diagnostics;
using System.Net;
using Asp.Versioning.Builder;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using NtStreamer.Application.Abstractions;
using NtStreamer.Core.Configuration;
using NtStreamer.Http.Mappers;
using NtStreamer.Http.Services;
using NtStreamer.SDK.Models.Requests;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Http.Controllers;

internal static class ChannelEndpoint
{
    internal static IEndpointRouteBuilder MapChannels(this IEndpointRouteBuilder builder, ApiVersionSet versionSet)
    {
        var channels = builder
           .MapGroup("/api/v{version:apiVersion}/channels")
           .WithTags("Channels")
           .WithApiVersionSet(versionSet)
           .MapToApiVersion(1);

        channels.MapGet("/", GetAllChannels).Produces<IReadOnlyList<ChannelInfoResponse>>();
        channels.MapGet("/{path}", GetChannel).Produces<ChannelInfoResponse>().Produces(404);
        channels.MapPatch("/{path}/enable", EnableChannel).Produces(200).Produces(404);
        channels.MapPatch("/{path}/disable", DisableChannel).Produces(200).Produces(404);
        channels.MapPost("/", AddSource).Produces<ChannelInfoResponse>(201).Produces(409);
        channels.MapPut("/{path}", UpdateSource).Produces<ChannelInfoResponse>().Produces(404).Produces(409);
        channels.MapDelete("/{path}", RemoveSource).Produces(200).Produces(404);

        return builder;
    }

    private static async Task<IResult> GetAllChannels(
        IChannelService service, StreamLinkFactory links, CancellationToken ct)
    {
        var states = await service.GetAllChannelsAsync(ct);
        var result = states.Select(s => DtoMapper.ToChannelInfo(s.Source, s.ActiveChannel, links)).ToList();
        return Results.Ok(result);
    }

    private static async Task<IResult> GetChannel(
        string path, IChannelService service, StreamLinkFactory links, CancellationToken ct)
    {
        var state = await service.GetChannelAsync(WebUtility.UrlDecode(path), ct);
        if (state == null) return Results.NotFound();
        return Results.Ok(DtoMapper.ToChannelInfo(state.Source, state.ActiveChannel, links));
    }

    private static async Task<IResult> EnableChannel(
        string path, IChannelService service, CancellationToken ct)
    {
        var success = await service.EnableAsync(WebUtility.UrlDecode(path), ct);
        return success ? Results.Ok() : Results.NotFound();
    }

    private static async Task<IResult> DisableChannel(
        string path, IChannelService service, CancellationToken ct)
    {
        var success = await service.DisableAsync(WebUtility.UrlDecode(path), ct);
        return success ? Results.Ok() : Results.NotFound();
    }

    private static async Task<IResult> AddSource(
        AddSourceRequest request, IChannelService service, StreamLinkFactory links, CancellationToken ct)
    {
        var config = ToSourceConfig(request);
        var state = await service.AddSourceAsync(config, ct);
        if (state == null) return Results.Conflict(new { error = $"Channel '{request.Path}' already exists" });
        return Results.Created($"/api/v1/channels/{state.Source.Path}", DtoMapper.ToChannelInfo(state.Source, state.ActiveChannel, links));
    }

    private static async Task<IResult> UpdateSource(
        string path, UpdateSourceRequest request, IChannelService service, StreamLinkFactory links, CancellationToken ct)
    {
        var config = ToSourceConfig(request);
        var state = await service.UpdateSourceAsync(WebUtility.UrlDecode(path), config, ct);
        if (state == null) return Results.NotFound();
        return Results.Ok(DtoMapper.ToChannelInfo(state.Source, state.ActiveChannel, links));
    }

    private static async Task<IResult> RemoveSource(
        string path, IChannelService service, CancellationToken ct)
    {
        var success = await service.RemoveSourceAsync(WebUtility.UrlDecode(path), ct);
        return success ? Results.Ok() : Results.NotFound();
    }

    private static SourceConfig ToSourceConfig(AddSourceRequest request) => request switch
    {
        AddFileSourceRequest file => new FileSourceConfig
        {
            Path = file.Path,
            Enabled = file.Enabled,
            FilePath = file.FilePath,
            Loop = file.Loop
        },
        AddGeneratorSourceRequest generator => new GeneratorSourceConfig
        {
            Path = generator.Path,
            Enabled = generator.Enabled,
            Width = generator.Width,
            Height = generator.Height,
            Fps = generator.Fps,
            Pattern = Convert(generator.Pattern)
        },
        _ => throw new ArgumentException($"Unknown source type: {request.GetType().Name}")
    };

    private static SourceConfig ToSourceConfig(UpdateSourceRequest request) => request switch
    {
        UpdateFileSourceRequest file => new FileSourceConfig
        {
            Path = file.Path,
            Enabled = file.Enabled,
            FilePath = file.FilePath,
            Loop = file.Loop
        },
        UpdateGeneratorSourceRequest generator => new GeneratorSourceConfig
        {
            Path = generator.Path,
            Enabled = generator.Enabled,
            Width = generator.Width,
            Height = generator.Height,
            Fps = generator.Fps,
            Pattern = Convert(generator.Pattern)
        },
        _ => throw new ArgumentException($"Unknown source type: {request.GetType().Name}")
    };

    private static Core.Models.FrameGeneratorType Convert(SDK.Models.Requests.FrameGeneratorType generatorType)
    {
        return generatorType switch
        {
            FrameGeneratorType.Box => Core.Models.FrameGeneratorType.Box,
            FrameGeneratorType.TvTest =>  Core.Models.FrameGeneratorType.TvTest,
            FrameGeneratorType.MovingBall =>  Core.Models.FrameGeneratorType.MovingBall,
        };
    }
}
