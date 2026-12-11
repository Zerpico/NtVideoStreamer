using NtStreamer.Core.Abstractions.Devices;
using NtStreamer.Core.Configuration;
using NtStreamer.Core.Models.Devices;

namespace NtStreamer.Application.Devices;

/// <param name="DeviceMissing">Устройства нет в системе (404), иначе конфиг ему не подходит (400)</param>
public sealed record DeviceSourceProblem(bool DeviceMissing, string Message);

/// <summary>
/// Проверка источника-устройства по живым устройствам: есть ли они, того ли типа и есть ли у них
/// заданные режимы. При проверке перед записью конфига подтверждённая занятость возвращается вызывающему.
/// </summary>
public static class DeviceSourceValidator
{
    /// <returns>null - источник подходит или режимы сейчас не прочитать (устройство занято)</returns>
    public static async Task<DeviceSourceProblem?> ValidateAsync(
        DeviceSourceConfig config, ICaptureDeviceService devices, CancellationToken ct, bool rejectBusy = false)
    {
        if (config.Validate() is { } error)
            return new DeviceSourceProblem(false, error);

        var list = await devices.GetDevicesAsync(ct).ConfigureAwait(false);
        if (CheckType(list, config.VideoDeviceId, CaptureDeviceType.Video) is { } videoProblem)
            return videoProblem;

        if (config.AudioDeviceId is { } audioId && CheckType(list, audioId, CaptureDeviceType.Audio) is { } audioProblem)
            return audioProblem;

        var checkingId = config.VideoDeviceId;
        try
        {
            var request = config.VideoMode?.ToRequest() ?? VideoModeRequest.Auto;
            if ((config.Transcoding?.Video is null || !request.IsAuto)
                && await devices.GetDetailsAsync(config.VideoDeviceId, ct).ConfigureAwait(false) is { } camera)
            {
                if (!camera.Video.Any(request.Matches))
                    return new DeviceSourceProblem(false, $"у камеры '{camera.Info.Name}' нет режима {request}.");
                if (config.Transcoding?.Video is null && request.SelectPassthrough(camera.Video) is null)
                    return new DeviceSourceProblem(false, $"у камеры '{camera.Info.Name}' нет сжатого режима {request}. Включите перекодирование видео или выберите другой режим.");
            }

            checkingId = config.AudioDeviceId;
            if (config is { AudioDeviceId: { } micId, AudioMode: { } mode }
                && await devices.GetDetailsAsync(micId, ct).ConfigureAwait(false) is { } mic
                && !mic.Audio.Contains(mode))
            {
                return new DeviceSourceProblem(false,
                    $"у микрофона '{mic.Info.Name}' нет режима {mode.SampleRate.Hz} Гц, {mode.Channels} кан., {mode.Codec}.");
            }
        }
        catch (CaptureDeviceBusyException) when (!rejectBusy || (checkingId != null && devices.IsBusy(checkingId)))
        {
            // Локальную сессию проверяет ChannelService перед записью с учётом редактируемого канала.
        }

        return null;
    }

    private static DeviceSourceProblem? CheckType(IReadOnlyList<CaptureDeviceInfo> list, string id, CaptureDeviceType type)
    {
        var device = list.FirstOrDefault(d => string.Equals(d.Id, id, StringComparison.OrdinalIgnoreCase));
        if (device is null)
            return new DeviceSourceProblem(true, $"устройство '{id}' не найдено.");

        return device.Type == type
            ? null
            : new DeviceSourceProblem(false, $"'{device.Name}' - не {(type == CaptureDeviceType.Video ? "камера" : "микрофон")}.");
    }
}
