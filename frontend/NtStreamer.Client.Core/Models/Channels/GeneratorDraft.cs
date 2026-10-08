using CommunityToolkit.Mvvm.ComponentModel;
using NtStreamer.Client.Core.Helpers;
using NtStreamer.SDK.Models;

namespace NtStreamer.Client.Core.Models.Channels;

/// <summary>
/// Черновик генератора тестового паттерна. Значения по умолчанию совпадают с серверными
/// (<see cref="GeneratorSourceConfig"/>), поэтому новый канал выглядит как старый.
/// </summary>
public sealed partial class GeneratorDraft : ObservableObject
{
    /// <remarks>
    /// Границы целые, но объявлены как <see cref="decimal"/>: ими же задаётся <c>Minimum</c>/
    /// <c>Maximum</c> контрола <c>NumericUpDown</c>, а тот оперирует десятичными, и XAML не
    /// подставляет целую константу в десятичное свойство. Печатаются они без дробной части
    /// («от 32 до 7680»), поэтому сообщения об ошибках от типа не зависят.
    /// </remarks>
    public const decimal MinWidth = 32;
    public const decimal MaxWidth = 7680;
    public const decimal MinHeight = 32;
    public const decimal MaxHeight = 4320;
    public const decimal MinFps = 1;
    public const decimal MaxFps = 240;

    /// <summary>Кодек, который берёт генератор, когда поле оставлено пустым (см. VideoGeneratorProducer).</summary>
    public const CodecType DefaultCodec = CodecType.H264;

    /// <summary>
    /// Видеокодеки, которые поднимает серверный генератор - список <c>VideoGeneratorProducer.SupportedCodecs</c>.
    /// Другой кодек сервер отклонит, поэтому выбирать дают только из этого.
    /// </summary>
    public static readonly IReadOnlyList<CodecType> SupportedCodecs =
    [
        CodecType.H264, CodecType.HEVC, CodecType.VVC,
        CodecType.VP8, CodecType.VP9,
        CodecType.MPEG2VIDEO, CodecType.MPEG4, CodecType.MJPEG
    ];

    /// <summary>Паттерны для списка выбора; порядок - как в перечислении.</summary>
    public static IReadOnlyList<EnumChoice<FrameGeneratorType>> PatternChoices { get; } =
        Enum.GetValues<FrameGeneratorType>()
            .Select(p => new EnumChoice<FrameGeneratorType>(p, SourceConfigDisplay.GetPatternLabel(p)))
            .ToArray();

    /// <summary>
    /// Кодеки для списка выбора, включая «не задавать»: при пустом значении поле в конфиге остаётся
    /// пустым и сервер берёт <see cref="DefaultCodec"/> сам, вместо того чтобы заранее вписать H.264.
    /// </summary>
    public static IReadOnlyList<EnumChoice<CodecType?>> CodecChoices { get; } =
    [
        new EnumChoice<CodecType?>(null, $"По умолчанию ({SourceConfigDisplay.GetCodecLabel(DefaultCodec)})"),
        .. SupportedCodecs.Select(c => new EnumChoice<CodecType?>(c, SourceConfigDisplay.GetCodecLabel(c)))
    ];

    [ObservableProperty]
    public partial int Width { get; set; } = 640;

    [ObservableProperty]
    public partial int Height { get; set; } = 480;

    [ObservableProperty]
    public partial int Fps { get; set; } = 25;

    [ObservableProperty]
    public partial FrameGeneratorType Pattern { get; set; } = FrameGeneratorType.Box;

    /// <summary>Целевой кодек видео; null - сервер возьмёт <see cref="DefaultCodec"/>.</summary>
    [ObservableProperty]
    public partial CodecType? VideoCodec { get; set; } = DefaultCodec;

    /// <summary>Возвращает параметры нового генератора к серверным значениям по умолчанию.</summary>
    public void Reset()
    {
        Width = 640;
        Height = 480;
        Fps = 25;
        Pattern = FrameGeneratorType.Box;
        VideoCodec = DefaultCodec;
    }

    /// <summary>Разворачивает конфиг канала в черновик.</summary>
    public void Load(GeneratorSourceConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);

        Width = config.Width;
        Height = config.Height;
        Fps = config.Fps;
        Pattern = config.Pattern;
        VideoCodec = config.VideoCodec;
    }

    /// <summary>Переносит черновик в конфиг (параметры, общие со всеми источниками, заполняет вызывающий).</summary>
    public void Apply(GeneratorSourceConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);

        config.Width = Width;
        config.Height = Height;
        config.Fps = Fps;
        config.Pattern = Pattern;
        config.VideoCodec = VideoCodec;
    }

    /// <summary>Проверка параметров: сервер примет и 8×8, но продюсер на таких размерах бесполезен;
    /// нечётные размеры генератор вообще не поднимает.</summary>
    /// <returns>Сообщение об ошибке или null, если всё в порядке.</returns>
    public string? Validate()
    {
        if (Width < MinWidth || Width > MaxWidth)
        {
            return $"Ширина - от {MinWidth} до {MaxWidth} пикселей.";
        }

        if (Height < MinHeight || Height > MaxHeight)
        {
            return $"Высота - от {MinHeight} до {MaxHeight} пикселей.";
        }

        if (Fps < MinFps || Fps > MaxFps)
        {
            return $"Частота кадров - от {MinFps} до {MaxFps}.";
        }

        // Генератор всегда кодируется в 4:2:0 (см. EncoderBuilder), а энкодеры этого формата не
        // открываются на нечётной ширине или высоте: канал с таким разрешением создался бы и упал
        // бы при запуске источника, поэтому правило проверяется здесь, на шаге ввода.
        if (Width % 2 != 0 || Height % 2 != 0)
        {
            return "Ширина и высота должны быть чётными - генератор кодирует кадр в 4:2:0.";
        }

        return null;
    }
}
