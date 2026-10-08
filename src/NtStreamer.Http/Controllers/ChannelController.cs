using System.Net;
using Asp.Versioning.Builder;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using NtStreamer.Application.Abstractions;
using NtStreamer.Application.Delivery;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Models;
using NtStreamer.Http.Mappers;
using NtStreamer.SDK.Models;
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
        channels.MapGet("/{path}/playback", GetPlaybackOptions).Produces<PlaybackOptionsResponse>().Produces(404);
        channels.MapPatch("/{path}/enable", EnableChannel).Produces(200).Produces(404);
        channels.MapPatch("/{path}/disable", DisableChannel).Produces(200).Produces(404);
        channels.MapPost("/", AddSource).Produces<ChannelInfoResponse>(201).Produces(409);
        channels.MapPut("/{path}", UpdateSource).Produces<ChannelInfoResponse>().Produces(404).Produces(409);
        channels.MapDelete("/{path}", RemoveSource).Produces(200).Produces(404);

        return builder;
    }

    private static async Task<IResult> GetAllChannels(
        IChannelService service, CancellationToken ct)
    {
        var states = await service.GetAllChannelsAsync(ct);
        var result = states.Select(s => DtoMapper.ToChannelInfo(s.Source, s.ActiveChannel)).ToList();
        return Results.Ok(result);
    }

    private static async Task<IResult> GetChannel(
        string path, IChannelService service, CancellationToken ct)
    {
        var state = await service.GetChannelAsync(WebUtility.UrlDecode(path), ct);
        if (state == null)
            return Results.NotFound();
        return Results.Ok(DtoMapper.ToChannelInfo(state.Source, state.ActiveChannel));
    }

    /// <summary>
    /// Способы воспроизведения канала (транспорт/контейнер/URL/кодеки).
    /// Это отдельный саб-ресурс: не свойство канала, а то, как сервер умеет его отдавать
    /// Клиент сам выбирает подходящий по своим возможностям.
    /// </summary>
    private static async Task<IResult> GetPlaybackOptions(
        string path,
        IChannelService service,
        IChannelRegistry channels,
        IStreamDeliveryCatalog catalog,
        CancellationToken ct)
    {
        var decodedPath = WebUtility.UrlDecode(path);

        var state = await service.GetChannelAsync(decodedPath, ct);
        if (state == null)
            return Results.NotFound();

        var channel = channels.TryGetChannel(decodedPath);
        if (channel == null)
            return Results.Ok(new PlaybackOptionsResponse());

        var options = catalog.GetOptionsFor(channel)
            .Select(o => new PlaybackOptionResponse
            {
                Id = o.Id,
                Transport = DtoMapper.ToSdkStreamTransport(o.Transport),
                Container = DtoMapper.ToSdkStreamContainer(o.Container),
                Path = o.Path,
                Tracks = o.Tracks
                    .Select(t => new PlaybackTrackResponse
                    {
                        Index = t.Index,
                        MediaType = DtoMapper.ToSdkMediaType(t.MediaType),
                        CodecType = DtoMapper.ToSdkCodecType(t.CodecType),
                        CodecHint = o.Container is { } c
                            ? StreamCodecCatalog.TryGetCodecHint(c, t.CodecType)
                            : null
                    })
                    .ToList()
            })
            .ToList();

        return Results.Ok(new PlaybackOptionsResponse { Options = options });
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
        SourceConfig request, IChannelService service, CancellationToken ct)
    {
        if (ValidateSource(request) is { } invalid)
            return invalid;

        var config = DtoMapper.ToSourceConfig(request);
        var state = await service.AddSourceAsync(config, ct);
        if (state == null)
            return Results.Problem(
                title: "Channel already exists",
                detail: $"Channel '{request.Path}' already exists",
                statusCode: StatusCodes.Status409Conflict);
        return Results.Created($"/api/v1/channels/{state.Source.Path}", DtoMapper.ToChannelInfo(state.Source, state.ActiveChannel));
    }

    private static async Task<IResult> UpdateSource(
        string path, SourceConfig request, IChannelService service, CancellationToken ct)
    {
        if (ValidateSource(request) is { } invalid)
            return invalid;

        var config = DtoMapper.ToSourceConfig(request);
        var state = await service.UpdateSourceAsync(WebUtility.UrlDecode(path), config, ct);
        if (state == null)
            return Results.NotFound();
        return Results.Ok(DtoMapper.ToChannelInfo(state.Source, state.ActiveChannel));
    }

    /// <summary>
    /// Проверка источника до маппинга: 400 с внятной причиной лучше, чем 500 из маппера или канал,
    /// заведённый с источником, который нечем запустить.
    /// </summary>
    /// <returns>Ответ с ошибкой либо null, если источник принят.</returns>
    private static IResult? ValidateSource(SourceConfig request)
    {
        // Файл берётся только из медиахранилища: без идентификатора продюсер не поднимется никогда.
        if (request is FileSourceConfig { StorageFileId: null })
            return Results.Problem(
                title: "Storage file is required",
                detail: $"Channel '{request.Path}': файл источника задаётся идентификатором медиахранилища (storageFileId).",
                statusCode: StatusCodes.Status400BadRequest);

        return null;
    }

    private static async Task<IResult> RemoveSource(string path, IChannelService service, CancellationToken ct)
    {
        var success = await service.RemoveSourceAsync(WebUtility.UrlDecode(path), ct);
        return success ? Results.Ok() : Results.NotFound();
    }
}
