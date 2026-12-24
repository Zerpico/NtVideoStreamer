using NtStreamer.Core.Models;
using NtStreamer.Core.Models.Devices;
using NtStreamer.SDK.Models.Responses;
using CoreBackend = NtStreamer.Core.Models.Devices.CaptureBackend;
using CoreDeviceType = NtStreamer.Core.Models.Devices.CaptureDeviceType;
using CoreFormatKind = NtStreamer.Core.Models.Devices.VideoFormatKind;
using SdkBackend = NtStreamer.SDK.Models.Responses.CaptureBackend;
using SdkDeviceType = NtStreamer.SDK.Models.Responses.CaptureDeviceType;
using SdkFormatKind = NtStreamer.SDK.Models.Responses.VideoFormatKind;
using SdkPixelFormat = NtStreamer.SDK.Models.PixelFormat;

namespace NtStreamer.Http.Mappers;

internal static class DeviceDtoMapper
{
    public static CaptureDeviceResponse ToDevice(CaptureDeviceInfo device, bool busy) => new()
    {
        Id = device.Id,
        Name = device.Name,
        Type = ToSdk(device.Type),
        Backend = ToSdk(device.Backend),
        Busy = busy,
    };

    public static CaptureDeviceDetailsResponse ToDeviceDetails(CaptureDeviceDetails details, bool busy)
    {
        var capabilities = new List<DeviceCapabilityResponse>(details.Video.Count + details.Audio.Count);
        capabilities.AddRange(details.Video.Select(ToVideoCapability));
        capabilities.AddRange(details.Audio.Select(ToAudioCapability));

        return new CaptureDeviceDetailsResponse
        {
            Id = details.Info.Id,
            Name = details.Info.Name,
            Type = ToSdk(details.Info.Type),
            Backend = ToSdk(details.Info.Backend),
            Busy = busy,
            Capabilities = capabilities,
        };
    }

    /// <summary>
    /// Формат из запроса снимка: имя кодека сжатого режима (<c>mjpeg</c>, <c>h264</c>) или формата
    /// сырых кадров (<c>nv12</c>, <c>yuyv422</c>), без учёта регистра.
    /// </summary>
    public static bool TryParseVideoFormat(string value, out VideoFormat format)
    {
        if (Enum.TryParse(value, ignoreCase: true, out SDK.Models.CodecType sdkCodec)
            && EnumDtoMapper.ToCoreCodecType(sdkCodec) is { } codec and (CodecType.MJPEG or CodecType.H264 or CodecType.HEVC))
        {
            format = VideoFormat.Compressed(codec);
            return true;
        }

        if (Enum.TryParse(value, ignoreCase: true, out SdkPixelFormat sdkPixel)
            && sdkPixel != SdkPixelFormat.Unknown
            && Enum.TryParse(sdkPixel.ToString(), out FramePixelFormat pixel))
        {
            format = VideoFormat.Raw(pixel);
            return true;
        }

        format = default;
        return false;
    }

    private static VideoCapabilityResponse ToVideoCapability(VideoCapability capability) => new()
    {
        Width = capability.Width,
        Height = capability.Height,
        PixelFormat = capability.Format.PixelFormat is { } pixel ? ToSdk(pixel) : null,
        Kind = capability.Format.Kind == CoreFormatKind.Compressed ? SdkFormatKind.Compressed : SdkFormatKind.Raw,
        Codec = capability.Format.Codec is { } codec ? EnumDtoMapper.ToSdkCodecType(codec) : null,
        Fps = capability.FrameRates.Select(r => Math.Round(r.Value, 2)).Distinct().ToList(),
    };

    public static AudioCapabilityResponse ToAudioCapability(AudioCapability capability) => new()
    {
        SampleRate = new SDK.Models.SampleRate(capability.SampleRate.Hz),
        Channels = capability.Channels,
        Codec = EnumDtoMapper.ToSdkCodecType(capability.Codec),
    };

    /// <exception cref="ArgumentException">Кодек не PCM-формат Core</exception>
    public static AudioCapability ToCore(AudioCapabilityResponse mode) => new(
        new SampleRate(mode.SampleRate.Hz),
        mode.Channels,
        EnumDtoMapper.ToCoreCodecType(mode.Codec) ?? throw new ArgumentException($"Неизвестный формат звука {mode.Codec}."));

    public static SDK.Models.DeviceVideoMode ToSdk(Core.Configuration.DeviceVideoMode mode) => new()
    {
        Width = mode.Width,
        Height = mode.Height,
        PixelFormat = mode.PixelFormat is { } pixel ? ToSdk(pixel) : null,
        Codec = mode.Codec is { } codec ? EnumDtoMapper.ToSdkCodecType(codec) : null,
        Fps = mode.Fps,
    };

    /// <exception cref="ArgumentException">Формат кадра или кодек неизвестен Core</exception>
    public static Core.Configuration.DeviceVideoMode ToCore(SDK.Models.DeviceVideoMode mode) => new()
    {
        Width = mode.Width,
        Height = mode.Height,
        PixelFormat = mode.PixelFormat is { } pixel ? ToCore(pixel) : null,
        Codec = mode.Codec is { } codec
            ? EnumDtoMapper.ToCoreCodecType(codec) ?? throw new ArgumentException($"Неизвестный кодек {codec}.")
            : null,
        Fps = mode.Fps,
    };

    // Имена SDK-перечисления совпадают с Core; незнакомое - Unknown.
    private static SdkPixelFormat ToSdk(FramePixelFormat format) =>
        Enum.TryParse(format.ToString(), out SdkPixelFormat sdk) ? sdk : SdkPixelFormat.Unknown;

    private static FramePixelFormat ToCore(SdkPixelFormat format) =>
        format != SdkPixelFormat.Unknown && Enum.TryParse(format.ToString(), out FramePixelFormat core)
            ? core
            : throw new ArgumentException($"Неизвестный формат кадра {format}.");

    private static SdkDeviceType ToSdk(CoreDeviceType type) => type switch
    {
        CoreDeviceType.Audio => SdkDeviceType.Audio,
        CoreDeviceType.Video => SdkDeviceType.Video,
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, null)
    };

    private static SdkBackend ToSdk(CoreBackend backend) => backend switch
    {
        CoreBackend.MediaFoundation => SdkBackend.MediaFoundation,
        CoreBackend.V4l2 => SdkBackend.V4l2,
        CoreBackend.Alsa => SdkBackend.Alsa,
        _ => throw new ArgumentOutOfRangeException(nameof(backend), backend, null),
    };
}
