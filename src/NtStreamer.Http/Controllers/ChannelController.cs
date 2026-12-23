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
using NtStreamer.Core.Models;
using NtStreamer.Core.Models.Delivery;
using NtStreamer.Core.Models.Devices;
using NtStreamer.Http.Infrastructure;
using NtStreamer.Http.Mappers;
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

        channels.MapGet("/", GetAllChannels).Produces<IReadOnlyList<ChannelInfoResponse>>();
        channels.MapGet("/{path}", GetChannel).Produces<ChannelInfoResponse>().Produces(404);
        channels.MapGet("/{path}/playback", GetPlaybackOptions).Produces<PlaybackOptionsResponse>().Produces(404);
        channels.MapPatch("/{path}/enable", EnableChannel).Produces(200).Produces(404).Produces(409);
        channels.MapPatch("/{path}/disable", DisableChannel).Produces(200).Produces(404);
        channels.MapPost("/", AddSource).Produces<ChannelInfoResponse>(201).Produces(400).Produces(404).Produces(409);
        channels.MapPut("/{path}", UpdateSource).Produces<ChannelInfoResponse>().Produces(400).Produces(404)
            .Produces(409);
        channels.MapDelete("/{path}", RemoveSource).Produces(200).Produces(404);

        // v2 - чтение размера кадра дробями. Ответы v1 сводят стороны к целым пикселям: старый клиент
        // на дроби упал бы бы на всём списке каналов. Только запись проверяется строже (см. ValidateSource).
        RouteGroupBuilder channelsV2 = builder
            .MapGroup("/api/v{version:apiVersion}/channels")
            .WithTags("Channels")
            .WithApiVersionSet(versionSet)
            .MapToApiVersion(2);

        channelsV2.MapGet("/", GetAllChannelsV2).Produces<IReadOnlyList<ChannelInfoResponse>>();
        channelsV2.MapGet("/{path}", GetChannelV2).Produces<ChannelInfoResponse>().Produces(404);
        channelsV2.MapPost("/", AddSourceV2).Produces<ChannelInfoResponse>(201).Produces(400).Produces(404).Produces(409);
        channelsV2.MapPut("/{path}", UpdateSourceV2).Produces<ChannelInfoResponse>().Produces(400).Produces(404)
            .Produces(409);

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

    private static async Task<IResult> AddSourceCore(SourceConfig request, IChannelService service, ICaptureDeviceService devices, CancellationToken ct, int apiVersion)
    {
        var (config, invalid) = await ToValidConfigAsync(request, apiVersion, devices, ct);
        if (invalid is not null)
            return invalid;

        ChannelState? state;
        try
        {
            state = await service.AddSourceAsync(config!, ct);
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
        var (config, invalid) = await ToValidConfigAsync(request, apiVersion, devices, ct);
        if (invalid is not null)
            return invalid;

        var decodedPath = WebUtility.UrlDecode(path);
        ChannelState? state;
        try
        {
            state = await service.UpdateSourceAsync(decodedPath, config!, ct);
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

    /// <summary>
    /// Проверка и маппинг источника. Устройство сверяется с подключёнными: нет такого - 404,
    /// не того типа или без заданного режима - 400.
    /// </summary>
    private static async Task<(Core.Configuration.SourceConfig? Config, IResult? Error)> ToValidConfigAsync(
        SourceConfig request, int apiVersion, ICaptureDeviceService devices, CancellationToken ct)
    {
        var sourceValidation = ValidateSource(request, apiVersion);
        if (sourceValidation.HasErrors)
            return (null, sourceValidation.ToResult());

        Core.Configuration.SourceConfig config;
        try
        {
            config = DtoMapper.ToSourceConfig(request);
        }
        catch (ArgumentException ex)
        {
            var validation = new ApiValidation().Add("source", ApiProblemCodes.InvalidValue,
                $"Канал «{request.Path}»: {ex.Message}");
            return (null, validation.ToResult());
        }

        if (config is Core.Configuration.DeviceSourceConfig device)
        {
            DeviceSourceProblem? problem;
            try { problem = await DeviceSourceValidator.ValidateAsync(device, devices, ct, rejectBusy: device.Enabled); }
            catch (CaptureDeviceBusyException ex) { return (null, DeviceBusy(request.Path, ex)); }
            if (problem is null)
                return (config, null);

            return problem.DeviceMissing
                ? (null, ApiProblems.Problem(
                    StatusCodes.Status404NotFound,
                    ApiProblemCodes.DeviceNotFound,
                    "Устройство не найдено",
                    $"Канал «{request.Path}»: {problem.Message}"))
                : (null, new ApiValidation().Add("videoDeviceId", ApiProblemCodes.InvalidValue,
                    $"Канал «{request.Path}»: {problem.Message}").ToResult());
        }

        return (config, null);
    }

    /// <summary>
    /// Проверка источника до маппинга: 400 с внятной причиной лучше, чем 500 из маппера или канал,
    /// заведённый с источником, который нечем запустить.
    /// </summary>
    /// <param name="apiVersion">Версия маршрута: правила перекодирования спрашивают только с v2.</param>
    /// <returns>Собранные нарушения; пустой список означает, что источник принят.</returns>
    private static ApiValidation ValidateSource(SourceConfig request, int apiVersion)
    {
        var validation = new ApiValidation();

        // Размеры генератора уходят прямо в byte[W*H*3/2] и в TimeSpan.TicksPerSecond / Fps:
        // без проверки API позволяет одним запросом съесть память или уронить продьюсер.
        if (request is GeneratorSourceConfig generator)
        {
            if (generator.Width is < GeneratorLimits.MinSide or > GeneratorLimits.MaxSide)
                validation.Add("width", ApiProblemCodes.OutOfRange,
                    $"Ширина генератора должна быть от {GeneratorLimits.MinSide} до {GeneratorLimits.MaxSide} пикселей.",
                    new Dictionary<string, object?> { ["min"] = GeneratorLimits.MinSide, ["max"] = GeneratorLimits.MaxSide });
            if (generator.Height is < GeneratorLimits.MinSide or > GeneratorLimits.MaxSide)
                validation.Add("height", ApiProblemCodes.OutOfRange,
                    $"Высота генератора должна быть от {GeneratorLimits.MinSide} до {GeneratorLimits.MaxSide} пикселей.",
                    new Dictionary<string, object?> { ["min"] = GeneratorLimits.MinSide, ["max"] = GeneratorLimits.MaxSide });

            if (generator.Width % 2 != 0)
                validation.Add("width", ApiProblemCodes.InvalidValue, "Ширина генератора должна быть чётной (YUV 4:2:0).");
            if (generator.Height % 2 != 0)
                validation.Add("height", ApiProblemCodes.InvalidValue, "Высота генератора должна быть чётной (YUV 4:2:0).");

            if (generator.Fps is < GeneratorLimits.MinFps or > GeneratorLimits.MaxFps)
                validation.Add("fps", ApiProblemCodes.OutOfRange,
                    $"Частота кадров должна быть от {GeneratorLimits.MinFps} до {GeneratorLimits.MaxFps} fps.",
                    new Dictionary<string, object?> { ["min"] = GeneratorLimits.MinFps, ["max"] = GeneratorLimits.MaxFps });

            if (!Enum.IsDefined(generator.Pattern))
                validation.Add("pattern", ApiProblemCodes.UnsupportedValue, "Неизвестный паттерн генератора.");

            if (apiVersion >= 2)
            {
                if (generator.Bitrate is < 0 or > TranscodeCatalog.MaxBitrateBps)
                    validation.Add("bitrate", ApiProblemCodes.OutOfRange,
                        $"Битрейт должен быть от 0 до {TranscodeCatalog.MaxBitrateBps} бит/с.",
                        new Dictionary<string, object?> { ["min"] = 0, ["max"] = TranscodeCatalog.MaxBitrateBps });
                if (generator.MaxBitrate is < 0 or > TranscodeCatalog.MaxBitrateBps)
                    validation.Add("maxBitrate", ApiProblemCodes.OutOfRange,
                        $"Потолок битрейта должен быть от 0 до {TranscodeCatalog.MaxBitrateBps} бит/с.",
                        new Dictionary<string, object?> { ["min"] = 0, ["max"] = TranscodeCatalog.MaxBitrateBps });
                if (generator.Quality is < TranscodeCatalog.MinQuality or > TranscodeCatalog.MaxQuality)
                    validation.Add("quality", ApiProblemCodes.OutOfRange,
                        $"Качество должно быть от {TranscodeCatalog.MinQuality} до {TranscodeCatalog.MaxQuality}.",
                        new Dictionary<string, object?> { ["min"] = TranscodeCatalog.MinQuality, ["max"] = TranscodeCatalog.MaxQuality });

                if (generator.Quality is not null && (generator.Bitrate is > 0 || generator.MaxBitrate is > 0))
                    validation.Add("quality", ApiProblemCodes.InvalidValue, "Качество и битрейт задаются по отдельности.");
            }
        }

        // Файл берётся только из медиахранилища: без идентификатора продюсер не поднимется никогда.
        if (request is FileSourceConfig { StorageFileId: null })
            validation.Add("storageFileId", ApiProblemCodes.Required,
                "Файл источника задаётся идентификатором медиахранилища.");

        // v1 обязана принимать то, что шлют старые клиенты: отказ сломал бы их молча вместо того,
        // чтобы честно отклонить на новой версии. Поэтому жёсткие правила - только v2.
        // Источника-устройства у старых клиентов нет: его правила действуют всегда.
        var transcoding = request switch
        {
            FileSourceConfig file when apiVersion >= 2 => file.Transcoding,
            DeviceSourceConfig device => device.Transcoding,
            _ => null
        };
        if (transcoding is not null)
        {
            var error = ValidateVideo(transcoding.Video) ?? ValidateAudio(transcoding.Audio);
            if (error is not null)
                validation.Add("transcoding", ApiProblemCodes.InvalidValue, $"Настройки перекодирования: {error}");
        }

        return validation;
    }

    private static string? ValidateVideo(VideoTranscodeConfig? video)
    {
        if (video is null)
        {
            return null;
        }

        if (!TranscodeCatalog.VideoCodecs.Contains(video.Codec))
        {
            return $"видео {video.Codec} сервер не отдаёт - выберите одно из {Join(TranscodeCatalog.VideoCodecs)}.";
        }

        if (video.Bitrate is < 0 or > TranscodeCatalog.MaxBitrateBps)
        {
            return $"битрейт видео - от 0 до {TranscodeCatalog.MaxBitrateBps} бит/с.";
        }

        if (video.MaxBitrate is < 0 or > TranscodeCatalog.MaxBitrateBps)
        {
            return $"потолок битрейта видео - от 0 до {TranscodeCatalog.MaxBitrateBps} бит/с.";
        }

        if (video.Quality is < TranscodeCatalog.MinQuality or > TranscodeCatalog.MaxQuality)
        {
            return $"качество видео - от {TranscodeCatalog.MinQuality} до {TranscodeCatalog.MaxQuality}.";
        }

        // Каждый кодировщик разрешил бы спор полей по-своему, поэтому смешивать их нельзя.
        if (video.Quality is not null && (video.Bitrate is > 0 || video.MaxBitrate is > 0))
        {
            return "качество и битрейт задаются по отдельности: при качестве битрейт не читается.";
        }

        // Нечётные пиксели не повод для отказа: резолвер ровняет их так же, как это делает ffmpeg.
        return ValidateSide(video.Width, "ширина") ?? ValidateSide(video.Height, "высота");
    }

    /// <summary>Спорны только доля и пиксели; «как в источнике» и пропорция понимается всегда.</summary>
    private static string? ValidateSide(double? value, string name)
    {
        return TranscodeCatalog.Unit(value) switch
        {
            SizeUnit.Scale when value is < TranscodeCatalog.MinScale or > TranscodeCatalog.MaxScale =>
                $"{name} - доля от источника только от {TranscodeCatalog.MinPercent} до {TranscodeCatalog.MaxPercent}%.",
            SizeUnit.Pixels when value > TranscodeCatalog.MaxSize =>
                $"{name} - не больше {TranscodeCatalog.MaxSize} пикселей.",
            _ => null
        };
    }

    private static string? ValidateAudio(AudioTranscodeConfig? audio)
    {
        if (audio is null)
        {
            return null;
        }

        if (!TranscodeCatalog.AudioCodecs.Contains(audio.Codec))
        {
            return $"аудио {audio.Codec} сервер не отдаёт - выберите одно из {Join(TranscodeCatalog.AudioCodecs)}.";
        }

        IReadOnlyList<SDK.Models.SampleRate> rates = TranscodeCatalog.SampleRatesFor(audio.Codec);
        if (!rates.Contains(audio.SampleRate))
        {
            return $"{audio.SampleRate.Hz} Гц - не частота для {audio.Codec}; допустимы: {string.Join(", ", rates.Select(r => r.Hz))}.";
        }

        // EncoderFactory сводит каналы к моно или стерео молча, а нечётное число ломает разметку
        // плана аудио: дальше по конвейеру это уже не ошибка, а битый поток.
        if (audio.Channels is < 1 or > TranscodeCatalog.MaxChannels)
        {
            return $"число каналов - от 1 до {TranscodeCatalog.MaxChannels}: больше сервер не делает.";
        }

        if (audio.Bitrate is < 0 or > TranscodeCatalog.MaxBitrateBps)
        {
            return $"битрейт аудио - от 0 до {TranscodeCatalog.MaxBitrateBps} бит/с.";
        }

        return null;
    }

    private static string Join(IReadOnlyList<SDK.Models.CodecType> codecs)
    {
        return string.Join(", ", codecs);
    }
}
