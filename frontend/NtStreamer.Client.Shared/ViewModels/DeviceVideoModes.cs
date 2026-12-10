using NtStreamer.SDK.Models;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Client.Shared.ViewModels;

/// <summary>Видео, которое пользователь хочет получить с камеры.</summary>
public readonly record struct DeviceVideoChoice(CodecType Codec, int Width, int Height, double Fps);

/// <summary>
/// Списки редактора канала-устройства (кодек → разрешение → FPS, каждое сужает следующее) и перевод
/// выбора в режим захвата. Кодек «с камеры» идёт как есть, остальные - с перекодированием.
/// </summary>
public static class DeviceVideoModes
{
    /// <summary>Сжатые кодеки камеры, которые сервер отдаёт как есть.</summary>
    public static IReadOnlyList<CodecType> CameraCodecs(IReadOnlyList<VideoCapabilityResponse> caps) =>
        TranscodeCatalog.VideoCodecs.Where(codec => IsCameraCodec(caps, codec)).ToList();

    /// <summary>Кодеки, которые получаются только перекодированием.</summary>
    public static IReadOnlyList<CodecType> TranscodeCodecs(IReadOnlyList<VideoCapabilityResponse> caps) =>
        TranscodeCatalog.VideoCodecs.Where(codec => !IsCameraCodec(caps, codec)).ToList();

    public static bool IsCameraCodec(IReadOnlyList<VideoCapabilityResponse> caps, CodecType codec) =>
        caps.Any(cap => cap.Codec == codec);

    /// <summary>Разрешения для кодека, от большего кадра к меньшему.</summary>
    public static IReadOnlyList<(int Width, int Height)> Sizes(
        IReadOnlyList<VideoCapabilityResponse> caps, CodecType codec) =>
        Usable(caps, codec)
            .Select(cap => (cap.Width, cap.Height))
            .Distinct()
            .OrderByDescending(size => size.Width * size.Height)
            .ThenByDescending(size => size.Width)
            .ToList();

    /// <summary>Частоты для кодека и разрешения, по убыванию.</summary>
    public static IReadOnlyList<double> Fps(
        IReadOnlyList<VideoCapabilityResponse> caps, CodecType codec, int width, int height) =>
        Usable(caps, codec)
            .Where(cap => cap.Width == width && cap.Height == height)
            .SelectMany(cap => cap.Fps)
            .Distinct()
            .OrderDescending()
            .ToList();

    /// <summary>
    /// Выбор при смене камеры: лучший сжатый режим (кадр, затем частота); сжатых нет - лучший сырой
    /// с перекодированием. null - у камеры нет режимов.
    /// </summary>
    public static DeviceVideoChoice? Best(IReadOnlyList<VideoCapabilityResponse> caps)
    {
        // Сортировка устойчивая: при равных кадре и частоте остаётся порядок каталога (H264 раньше MJPEG).
        VideoCapabilityResponse? best = TranscodeCatalog.VideoCodecs
            .SelectMany(codec => caps.Where(cap => cap.Codec == codec))
            .OrderByDescending(Area)
            .ThenByDescending(MaxFps)
            .FirstOrDefault();

        return best is { Codec: { } codec }
            ? new DeviceVideoChoice(codec, best.Width, best.Height, MaxFps(best))
            : BestRaw(caps, TranscodeCatalog.VideoCodecs[0]);
    }

    /// <summary>
    /// Смена кодека: разрешение и частота остаются, если кодек их даёт. Переход с кодека камеры на
    /// перекодирование ставит лучший сырой режим - ему не нужно декодирование.
    /// </summary>
    public static DeviceVideoChoice WithCodec(
        IReadOnlyList<VideoCapabilityResponse> caps, DeviceVideoChoice choice, CodecType codec)
    {
        if (IsCameraCodec(caps, choice.Codec) && !IsCameraCodec(caps, codec) && BestRaw(caps, codec) is { } raw)
            return raw;

        return Narrow(caps, choice with { Codec = codec });
    }

    /// <summary>Смена разрешения: частота остаётся, если она есть у нового разрешения.</summary>
    public static DeviceVideoChoice WithSize(
        IReadOnlyList<VideoCapabilityResponse> caps, DeviceVideoChoice choice, int width, int height) =>
        Narrow(caps, choice with { Width = width, Height = height });

    /// <summary>
    /// Режим захвата для выбора. Кодек камеры - её сжатый режим; иначе сырой (без декодирования),
    /// а если сырой не даёт выбранную частоту - сжатый с декодированием. null - такого режима нет.
    /// </summary>
    public static DeviceVideoMode? Capture(IReadOnlyList<VideoCapabilityResponse> caps, DeviceVideoChoice choice)
    {
        bool cameraCodec = IsCameraCodec(caps, choice.Codec);
        VideoCapabilityResponse? cap = caps
            .Where(cap => cap.Width == choice.Width && cap.Height == choice.Height && cap.Fps.Contains(choice.Fps))
            .Where(cap => !cameraCodec || cap.Codec == choice.Codec)
            .OrderBy(cap => cap.Kind != VideoFormatKind.Raw)
            .FirstOrDefault();

        return cap is null
            ? null
            : new DeviceVideoMode
            {
                Width = cap.Width,
                Height = cap.Height,
                PixelFormat = cap.PixelFormat,
                Codec = cap.Codec,
                Fps = choice.Fps
            };
    }

    /// <summary>
    /// Выбор из сохранённого конфига: кодек перекодирования, если он задан, иначе кодек режима.
    /// Без режима - как при выборе камеры, но с кодеком перекодирования, если он задан.
    /// </summary>
    public static DeviceVideoChoice? FromConfig(IReadOnlyList<VideoCapabilityResponse> caps, DeviceSourceConfig config)
    {
        if (config.VideoMode is not { } mode)
        {
            return Best(caps) is { } best && config.Transcoding?.Video is { } video
                ? WithCodec(caps, best, video.Codec)
                : Best(caps);
        }

        CodecType codec = config.Transcoding?.Video?.Codec ?? mode.Codec ?? TranscodeCatalog.VideoCodecs[0];
        double fps = mode.Fps ?? caps
            .Where(cap => cap.Width == mode.Width && cap.Height == mode.Height
                          && cap.PixelFormat == mode.PixelFormat && cap.Codec == mode.Codec)
            .Select(MaxFps)
            .DefaultIfEmpty()
            .Max();

        return Narrow(caps, new DeviceVideoChoice(codec, mode.Width, mode.Height, fps));
    }

    // Кодек камеры - только его режимы; перекодирование - любой режим камеры.
    private static IEnumerable<VideoCapabilityResponse> Usable(
        IReadOnlyList<VideoCapabilityResponse> caps, CodecType codec) =>
        IsCameraCodec(caps, codec) ? caps.Where(cap => cap.Codec == codec) : caps;

    private static DeviceVideoChoice? BestRaw(IReadOnlyList<VideoCapabilityResponse> caps, CodecType codec)
    {
        VideoCapabilityResponse? best = caps
            .Where(cap => cap.Kind == VideoFormatKind.Raw)
            .OrderByDescending(Area)
            .ThenByDescending(MaxFps)
            .FirstOrDefault();

        return best is null ? null : new DeviceVideoChoice(codec, best.Width, best.Height, MaxFps(best));
    }

    // Разрешение и частота, которых кодек не даёт, сменяются на первые из списка.
    private static DeviceVideoChoice Narrow(IReadOnlyList<VideoCapabilityResponse> caps, DeviceVideoChoice choice)
    {
        IReadOnlyList<(int Width, int Height)> sizes = Sizes(caps, choice.Codec);
        if (sizes.Count > 0 && !sizes.Contains((choice.Width, choice.Height)))
            choice = choice with { Width = sizes[0].Width, Height = sizes[0].Height };

        IReadOnlyList<double> fps = Fps(caps, choice.Codec, choice.Width, choice.Height);
        if (fps.Count > 0 && !fps.Contains(choice.Fps))
            choice = choice with { Fps = fps[0] };

        return choice;
    }

    private static int Area(VideoCapabilityResponse cap) => cap.Width * cap.Height;

    private static double MaxFps(VideoCapabilityResponse cap) => cap.Fps.DefaultIfEmpty().Max();
}
