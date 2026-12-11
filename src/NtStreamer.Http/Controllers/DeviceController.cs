using System.Globalization;
using Asp.Versioning.Builder;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;
using NtStreamer.Core.Abstractions.Devices;
using NtStreamer.Core.Models.Devices;
using NtStreamer.Http.Mappers;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Http.Controllers;

internal static class DeviceEndpoint
{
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
        if (width <= 0 || height <= 0)
        {
            return Results.Problem(title: "Invalid mode", detail: "Ширина и высота должны быть положительными.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        VideoFormat? videoFormat = null;
        if (!string.IsNullOrWhiteSpace(format))
        {
            if (!DeviceDtoMapper.TryParseVideoFormat(format.Trim(), out var parsed))
            {
                return Results.Problem(title: "Invalid mode", detail: $"Неизвестный формат кадра '{format}'.",
                    statusCode: StatusCodes.Status400BadRequest);
            }

            videoFormat = parsed;
        }

        var mode = new VideoModeRequest(width, height, videoFormat);
        try
        {
            DeviceSnapshot? snapshot = await devices.GetSnapshotAsync(id, mode, cancellationToken);
            if (snapshot is null)
            {
                return Results.Problem(title: "Device not found", detail: $"Устройство '{id}' не найдено.",
                    statusCode: StatusCodes.Status404NotFound);
            }

            http.Response.Headers.CacheControl = $"private, max-age={SnapshotMaxAge}";
            http.Response.Headers.Age = ((int)snapshot.Age.TotalSeconds).ToString(CultureInfo.InvariantCulture);
            return Results.File(snapshot.Jpeg, "image/jpeg");
        }
        catch (UnauthorizedAccessException ex)
        {
            return Results.Problem(title: "Device access denied", detail: ex.Message, statusCode: StatusCodes.Status403Forbidden);
        }
        catch (CaptureModeNotSupportedException ex)
        {
            return Results.Problem(title: "Mode not supported", detail: ex.Message,
                statusCode: StatusCodes.Status400BadRequest);
        }
        catch (CaptureThrottledException ex)
        {
            int retryAfter = Math.Max(1, (int)Math.Ceiling(ex.RetryAfter.TotalSeconds));
            http.Response.Headers.RetryAfter = retryAfter.ToString(CultureInfo.InvariantCulture);
            return Results.Problem(title: "Too many requests", detail: ex.Message,
                statusCode: StatusCodes.Status429TooManyRequests);
        }
        catch (CaptureDeviceBusyException ex)
        {
            loggerFactory.CreateLogger(typeof(DeviceEndpoint)).LogInformation(ex, "Capture device {Id} is busy", id);
            return Results.Problem(title: "Device is busy", detail: ex.Message,
                statusCode: StatusCodes.Status409Conflict);
        }
        catch (CaptureStreamException ex)
        {
            loggerFactory.CreateLogger(typeof(DeviceEndpoint)).LogWarning(ex, "Snapshot read failed for {DeviceId} ({Mode})", id, mode);
            return Results.Problem(title: "Snapshot capture failed", detail: ex.Message, statusCode: StatusCodes.Status503ServiceUnavailable);
        }
        catch (CaptureDeviceNotFoundException ex)
        {
            return Results.Problem(title: "Device not found", detail: ex.Message, statusCode: StatusCodes.Status404NotFound);
        }
        catch (TimeoutException ex)
        {
            loggerFactory.CreateLogger(typeof(DeviceEndpoint)).LogWarning("Snapshot of capture device {Id} timed out", id);
            return Results.Problem(title: "Device timeout", detail: ex.Message,
                statusCode: StatusCodes.Status504GatewayTimeout);
        }
    }

    /// <summary> Сколько секунд клиент может не перезапрашивать снимок: столько же живёт кэш на сервере </summary>
    private const int SnapshotMaxAge = 5;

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
                ? Results.Problem(title: "Device not found", detail: $"Устройство '{id}' не найдено.",
                    statusCode: StatusCodes.Status404NotFound)
                : Results.Ok(DeviceDtoMapper.ToDeviceDetails(details, devices.IsBusy(details.Info.Id)));
        }
        catch (UnauthorizedAccessException ex)
        {
            return Results.Problem(title: "Device access denied", detail: ex.Message, statusCode: StatusCodes.Status403Forbidden);
        }
        catch (CaptureDeviceNotFoundException ex)
        {
            return Results.Problem(title: "Device not found", detail: ex.Message, statusCode: StatusCodes.Status404NotFound);
        }
        catch (CaptureDeviceBusyException ex)
        {
            loggerFactory.CreateLogger(typeof(DeviceEndpoint)).LogInformation(ex, "Capture device {Id} is busy", id);
            return Results.Problem(title: "Device is busy", detail: ex.Message,
                statusCode: StatusCodes.Status409Conflict);
        }
    }
}
