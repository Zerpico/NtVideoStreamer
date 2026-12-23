using System.Globalization;
using Asp.Versioning.Builder;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;
using NtStreamer.Core.Abstractions.Devices;
using NtStreamer.Core.Models.Devices;
using NtStreamer.Http.Infrastructure;
using NtStreamer.Http.Mappers;
using NtStreamer.SDK.Problems;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Http.Controllers;

internal static class DeviceEndpoint
{
    /// <summary> Сколько секунд клиент может не перезапрашивать снимок: столько же живёт кэш на сервере </summary>
    private const int SnapshotMaxAge = 5;

    internal static IEndpointRouteBuilder MapDevices(this IEndpointRouteBuilder builder, ApiVersionSet versionSet)
    {
        var devicesV1 = builder
           .MapGroup("/api/v{version:apiVersion}/devices")
           .WithTags("Devices")
           .WithApiVersionSet(versionSet)
           .MapToApiVersion(1);

        devicesV1.MapGet("/", GetDevices)
            .Produces<IReadOnlyList<CaptureDeviceResponse>>();
        devicesV1.MapGet("/{id}", GetDevice)
            .Produces<CaptureDeviceDetailsResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        devicesV1.MapGet("/{id}/snapshot", GetSnapshot)
            .Produces(StatusCodes.Status200OK, contentType: "image/jpeg")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status504GatewayTimeout);

        return builder;
    }

    /// <summary>
    /// Один кадр с камеры в JPEG. Без параметров сохраняет текущий режим, если он подходит для JPEG.
    /// Иначе выбирает самый крупный подходящий режим.
    /// </summary>
    private static async Task<IResult> GetSnapshot(
        string id,
        int? width,
        int? height,
        string? format,
        HttpContext http,
        ICaptureDeviceService devices,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var validation = new ApiValidation();
        if (width is <= 0)
            validation.Add("width", ApiProblemCodes.OutOfRange, "Ширина должна быть положительной.", new Dictionary<string, object?> { ["min"] = 1 });
        if (height is <= 0)
            validation.Add("height", ApiProblemCodes.OutOfRange, "Высота должна быть положительной.", new Dictionary<string, object?> { ["min"] = 1 });

        VideoFormat? videoFormat = null;
        if (!string.IsNullOrWhiteSpace(format))
        {
            if (!DeviceDtoMapper.TryParseVideoFormat(format.Trim(), out var parsed))
            {
                validation.Add("format", ApiProblemCodes.UnsupportedValue, $"Неизвестный формат кадра «{format}».");
            }
            else
            {
                videoFormat = parsed;
            }
        }

        if (validation.HasErrors)
            return validation.ToResult();

        var mode = new VideoModeRequest(width, height, videoFormat);
        try
        {
            DeviceSnapshot? snapshot = await devices.GetSnapshotAsync(id, mode, cancellationToken);
            if (snapshot is null)
            {
                return ApiProblems.Problem(StatusCodes.Status404NotFound,
                    ApiProblemCodes.DeviceNotFound, "Устройство не найдено", $"Устройство «{id}» не найдено.");
            }

            http.Response.Headers.CacheControl = $"private, max-age={SnapshotMaxAge}";
            http.Response.Headers.Age = ((int)snapshot.Age.TotalSeconds).ToString(CultureInfo.InvariantCulture);
            return Results.File(snapshot.Jpeg, "image/jpeg");
        }
        catch (UnauthorizedAccessException ex)
        {
            return ApiProblems.Problem(StatusCodes.Status403Forbidden,
                ApiProblemCodes.DeviceAccessDenied, "Доступ к устройству запрещён", ex.Message);
        }
        catch (CaptureModeNotSupportedException ex)
        {
            return ApiProblems.Problem(StatusCodes.Status400BadRequest,
                ApiProblemCodes.DeviceModeNotSupported, "Режим не поддерживается", ex.Message);
        }
        catch (CaptureThrottledException ex)
        {
            int retryAfter = Math.Max(1, (int)Math.Ceiling(ex.RetryAfter.TotalSeconds));
            http.Response.Headers.RetryAfter = retryAfter.ToString(CultureInfo.InvariantCulture);
            return ApiProblems.Problem(StatusCodes.Status429TooManyRequests,
                ApiProblemCodes.RateLimited, "Слишком много запросов", ex.Message);
        }
        catch (CaptureDeviceBusyException ex)
        {
            loggerFactory.CreateLogger(typeof(DeviceEndpoint)).LogInformation(ex, "Capture device {Id} is busy", id);
            return ApiProblems.Problem(StatusCodes.Status409Conflict,
                ApiProblemCodes.DeviceBusy, "Устройство занято", ex.Message);
        }
        catch (CaptureStreamException ex)
        {
            loggerFactory.CreateLogger(typeof(DeviceEndpoint)).LogWarning(ex, "Snapshot read failed for {DeviceId} ({Mode})", id, mode);
            return ApiProblems.Problem(StatusCodes.Status503ServiceUnavailable,
                ApiProblemCodes.DeviceUnavailable, "Не удалось получить кадр", ex.Message);
        }
        catch (CaptureDeviceNotFoundException ex)
        {
            return ApiProblems.Problem(StatusCodes.Status404NotFound,
                ApiProblemCodes.DeviceNotFound, "Устройство не найдено", ex.Message);
        }
        catch (TimeoutException)
        {
            loggerFactory.CreateLogger(typeof(DeviceEndpoint)).LogWarning("Snapshot of capture device {Id} timed out", id);
            return ApiProblems.Problem(StatusCodes.Status504GatewayTimeout,
                ApiProblemCodes.DeviceTimeout, "Устройство не ответило", "Камера не ответила вовремя. Попробуйте ещё раз.");
        }
    }


    private static async Task<IResult> GetDevices(ICaptureDeviceService devices, CancellationToken cancellationToken)
    {
        IReadOnlyList<CaptureDeviceInfo> list = await devices.GetDevicesAsync(cancellationToken);
        return Results.Ok(list.Select(device => DeviceDtoMapper.ToDevice(device, devices.IsBusy(device.Id))).ToList());
    }

    private static async Task<IResult> GetDevice(
        string id,
        ICaptureDeviceService devices,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        try
        {
            CaptureDeviceDetails? details = await devices.GetDetailsAsync(id, cancellationToken);
            return details is null
                ? ApiProblems.Problem(StatusCodes.Status404NotFound,
                    ApiProblemCodes.DeviceNotFound, "Устройство не найдено", $"Устройство «{id}» не найдено.")
                : Results.Ok(DeviceDtoMapper.ToDeviceDetails(details, devices.IsBusy(details.Info.Id)));
        }
        catch (UnauthorizedAccessException ex)
        {
            return ApiProblems.Problem(StatusCodes.Status403Forbidden,
                ApiProblemCodes.DeviceAccessDenied, "Доступ к устройству запрещён", ex.Message);
        }
        catch (CaptureDeviceNotFoundException ex)
        {
            return ApiProblems.Problem(StatusCodes.Status404NotFound,
                ApiProblemCodes.DeviceNotFound, "Устройство не найдено", ex.Message);
        }
        catch (CaptureDeviceBusyException ex)
        {
            loggerFactory.CreateLogger(typeof(DeviceEndpoint)).LogInformation(ex, "Capture device {Id} is busy", id);
            return ApiProblems.Problem(StatusCodes.Status409Conflict,
                ApiProblemCodes.DeviceBusy, "Устройство занято", ex.Message);
        }
    }
}
