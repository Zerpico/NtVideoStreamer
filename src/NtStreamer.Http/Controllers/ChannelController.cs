using System.Net;
using Asp.Versioning.Builder;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using NtStreamer.Application.Abstractions;
using NtStreamer.Application.Delivery;
using NtStreamer.Application.Devices;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Abstractions.Devices;
using NtStreamer.Core.Models.Delivery;
using NtStreamer.Core.Models.Devices;
using NtStreamer.Http.Infrastructure;
using NtStreamer.Http.Mappers;
using NtStreamer.Http.Validation;
using NtStreamer.Http.Validation.Channels;
using NtStreamer.SDK.Problems;
using NtStreamer.SDK.Models;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Http.Controllers;

internal static class ChannelEndpoint
{
    internal static IEndpointRouteBuilder MapChannels(this IEndpointRouteBuilder builder, ApiVersionSet versionSet)
    {
        RouteGroupBuilder channels = builder
            .MapGroup("/api/v{version:apiVersion}/channels")
            .WithTags("Channels")
            .WithApiVersionSet(versionSet)
            .MapToApiVersion(1);

        channels.WithMetadata(new ObsoleteAttribute("API v1 для каналов устарел; используйте v2."));

        channels.MapGet("/", GetAllChannels).Produces<IReadOnlyList<ChannelInfoResponse>>();
        channels.MapGet("/{path}", GetChannel).Produces<ChannelInfoResponse>().Produces(404);
        channels.MapGet("/{path}/playback", GetPlaybackOptions).Produces<PlaybackOptionsResponse>().Produces(404);
        channels.MapPatch("/{path}/enable", EnableChannel).Produces(200).Produces(404).Produces(409);
        channels.MapPatch("/{path}/disable", DisableChannel).Produces(200).Produces(404);
        channels.MapPost("/", AddSource).Produces<ChannelInfoResponse>(201)
            .Produces(400).Produces(404).Produces(409)
            .WithValidation<ChannelSourceV1Validator>();
        channels.MapPut("/{path}", UpdateSource).Produces<ChannelInfoResponse>()
            .Produces(400).Produces(404).Produces(409)
            .WithValidation<ChannelSourceV1Validator>();
        channels.MapDelete("/{path}", RemoveSource).Produces(200).Produces(404);

        // v2 - чтение размера кадра дробями. Ответы v1 сводят стороны к целым пикселям: старый клиент
        // на дроби упал бы бы на всём списке каналов. Только запись проверяется строже (см. ChannelSourceV2Validator).
        RouteGroupBuilder channelsV2 = builder
            .MapGroup("/api/v{version:apiVersion}/channels")
            .WithTags("Channels")
            .WithApiVersionSet(versionSet)
            .MapToApiVersion(2);

        channelsV2.MapGet("/", GetAllChannelsV2).Produces<IReadOnlyList<ChannelInfoResponse>>();
        channelsV2.MapGet("/{path}", GetChannelV2).Produces<ChannelInfoResponse>().Produces(404);
        channelsV2.MapPost("/", AddSourceV2).Produces<ChannelInfoResponse>(201).Produces(400).Produces(404).Produces(409)
            .WithValidation<ChannelSourceV2Validator>();
        channelsV2.MapPut("/{path}", UpdateSourceV2).Produces<ChannelInfoResponse>().Produces(400).Produces(404)
            .Produces(409)
            .WithValidation<ChannelSourceV2Validator>();

        return builder;
    }

    private static Task<IResult> GetAllChannels(IChannelService service, CancellationToken ct)
    {
        return GetAllChannelsCore(service, ct, true);
    }

    private static Task<IResult> GetAllChannelsV2(IChannelService service, CancellationToken ct)
    {
        return GetAllChannelsCore(service, ct, false);
    }

    private static async Task<IResult> GetAllChannelsCore(IChannelService service, CancellationToken ct, bool legacySizes)
    {
        IReadOnlyList<ChannelState> states = await service.GetAllChannelsAsync(ct);
        var result = states.Select(s => DtoMapper.ToChannelInfo(s, legacySizes)).ToList();
        return Results.Ok(result);
    }

    private static Task<IResult> GetChannel(string path, IChannelService service, CancellationToken ct)
    {
        return GetChannelCore(path, service, ct, true);
    }

    private static Task<IResult> GetChannelV2(string path, IChannelService service, CancellationToken ct)
    {
        return GetChannelCore(path, service, ct, false);
    }

    private static async Task<IResult> GetChannelCore(string path, IChannelService service, CancellationToken ct, bool legacySizes)
    {
        ChannelState? state = await service.GetChannelAsync(WebUtility.UrlDecode(path), ct);
        if (state == null)
            return ChannelNotFound(path);

        return Results.Ok(DtoMapper.ToChannelInfo(state, legacySizes));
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

        ChannelState? state = await service.GetChannelAsync(decodedPath, ct);
        if (state == null)
            return ChannelNotFound(decodedPath);

        IMediaChannel? channel = channels.TryGetChannel(decodedPath);
        if (channel == null || channel.Tracks.Count == 0 || state.Status.Phase is Core.Models.ChannelPhase.Stopped or Core.Models.ChannelPhase.Disabled)
        {
            return Results.Ok(new PlaybackOptionsResponse());
        }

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
        var decodedPath = WebUtility.UrlDecode(path);
        try
        {
            var success = await service.EnableAsync(decodedPath, ct);
            return success ? Results.Ok() : ChannelNotFound(decodedPath);
        }
        catch (CaptureDeviceBusyException ex)
        {
            return DeviceBusy(path, ex);
        }
    }

    private static IResult ChannelNotFound(string path) =>
        ApiProblems.Problem(
            StatusCodes.Status404NotFound,
            ApiProblemCodes.ChannelNotFound,
            "Канал не найден",
            $"Канал «{path}» не найден.");

    private static IResult DeviceBusy(string path, CaptureDeviceBusyException ex) =>
        ApiProblems.Problem(
            StatusCodes.Status409Conflict,
            ApiProblemCodes.DeviceBusy,
            "Устройство занято",
            $"Канал «{path}» не может использовать устройство: {ex.Message}");

    private static async Task<IResult> DisableChannel(
        string path, IChannelService service, CancellationToken ct)
    {
        var decodedPath = WebUtility.UrlDecode(path);
        var success = await service.DisableAsync(decodedPath, ct);
        return success ? Results.Ok() : ChannelNotFound(decodedPath);
    }

    private static Task<IResult> AddSource(SourceConfig request, IChannelService service, ICaptureDeviceService devices, CancellationToken ct)
    {
        return AddSourceCore(request, service, devices, ct, 1);
    }

    private static Task<IResult> AddSourceV2(SourceConfig request, IChannelService service, ICaptureDeviceService devices, CancellationToken ct)
    {
        return AddSourceCore(request, service, devices, ct, 2);
    }

    private static async Task<IResult> AddSourceCore(SourceConfig request, IChannelService service, ICaptureDeviceService devices,
        CancellationToken ct, int apiVersion)
    {
        Core.Configuration.SourceConfig config;
        try
        {
            config = DtoMapper.ToSourceConfig(request);
        }
        catch (ArgumentException ex)
        {
            return SourceMappingError(request.Path, ex);
        }

        if (await ValidateDeviceSourceAsync(request.Path, config, devices, ct) is { } deviceError)
            return deviceError;

        ChannelState? state;
        try
        {
            state = await service.AddSourceAsync(config, ct);
        }
        catch (CaptureDeviceBusyException ex)
        {
            return DeviceBusy(request.Path, ex);
        }

        if (state == null)
        {
            return ApiProblems.Problem(
                StatusCodes.Status409Conflict,
                ApiProblemCodes.ChannelAlreadyExists,
                "Канал уже существует",
                $"Канал «{request.Path}» уже существует.");
        }

        return Results.Created($"/api/v{apiVersion}/channels/{state.Source.Path}",
            DtoMapper.ToChannelInfo(state, apiVersion < 2));
    }

    private static Task<IResult> UpdateSource(string path, SourceConfig request, IChannelService service, ICaptureDeviceService devices, CancellationToken ct)
    {
        return UpdateSourceCore(path, request, service, devices, ct, 1);
    }

    private static Task<IResult> UpdateSourceV2(string path, SourceConfig request, IChannelService service, ICaptureDeviceService devices, CancellationToken ct)
    {
        return UpdateSourceCore(path, request, service, devices, ct, 2);
    }

    private static async Task<IResult> UpdateSourceCore(string path, SourceConfig request,
        IChannelService service, ICaptureDeviceService devices, CancellationToken ct, int apiVersion)
    {
        Core.Configuration.SourceConfig config;
        try
        {
            config = DtoMapper.ToSourceConfig(request);
        }
        catch (ArgumentException ex)
        {
            return SourceMappingError(request.Path, ex);
        }

        if (await ValidateDeviceSourceAsync(request.Path, config, devices, ct) is { } deviceError)
            return deviceError;

        var decodedPath = WebUtility.UrlDecode(path);
        ChannelState? state;
        try
        {
            state = await service.UpdateSourceAsync(decodedPath, config, ct);
        }
        catch (CaptureDeviceBusyException ex)
        {
            return DeviceBusy(request.Path, ex);
        }

        if (state == null)
            return ChannelNotFound(decodedPath);

        return Results.Ok(DtoMapper.ToChannelInfo(state, apiVersion < 2));
    }

    private static async Task<IResult> RemoveSource(string path, IChannelService service, CancellationToken ct)
    {
        var decodedPath = WebUtility.UrlDecode(path);
        var success = await service.RemoveSourceAsync(decodedPath, ct);
        return success ? Results.Ok() : ChannelNotFound(decodedPath);
    }

    private static IResult SourceMappingError(string path, ArgumentException ex) =>
        new ApiValidationResult()
            .Add("source", ApiProblemCodes.InvalidValue, $"Канал «{path}»: {ex.Message}")
            .ToResult();

    /// <summary>
    /// Проверяет источник-устройство по подключённым устройствам: нет такого - 404,
    /// не того типа или без заданного режима - 400, устройство занято - 409.
    /// Возвращает null, если источник не устройство или проверка прошла.
    /// </summary>
    private static async Task<IResult?> ValidateDeviceSourceAsync(string path, Core.Configuration.SourceConfig config, ICaptureDeviceService devices, CancellationToken ct)
    {
        if (config is not Core.Configuration.DeviceSourceConfig device)
            return null;

        DeviceSourceProblem? problem;
        try
        {
            problem = await DeviceSourceValidator.ValidateAsync(device, devices, ct, rejectBusy: device.Enabled);
        }
        catch (CaptureDeviceBusyException ex)
        {
            return DeviceBusy(path, ex);
        }

        if (problem is null)
            return null;

        if (problem.DeviceMissing)
            return ApiProblems.Problem(
                StatusCodes.Status404NotFound,
                ApiProblemCodes.DeviceNotFound,
                "Устройство не найдено",
                $"Канал «{path}»: {problem.Message}");

        return new ApiValidationResult()
            .Add("videoDeviceId", ApiProblemCodes.InvalidValue, $"Канал «{path}»: {problem.Message}")
            .ToResult();
    }
}
