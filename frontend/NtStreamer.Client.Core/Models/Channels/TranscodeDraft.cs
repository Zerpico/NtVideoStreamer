using System.Drawing;
using CommunityToolkit.Mvvm.ComponentModel;
using NtStreamer.Client.Core.Helpers;
using NtStreamer.SDK.Models;

namespace NtStreamer.Client.Core.Models.Channels;

/// <summary>
/// Черновик блока перекодирования. Размер и битрейт хранятся намерением человека, а в контракт их
/// переводит <see cref="Build"/> с оглядкой на версию сервера: новый понимает дроби и качество,
/// старому считаются точные пиксели и постоянный битрейт. Так UI остаётся без ветвлений по версии.
/// </summary>
public sealed partial class TranscodeDraft : ObservableObject
{
    /// <summary>Потолок битрейта в кбит/с; в контракте - биты/с (<see cref="TranscodeCatalog.MaxBitrateBps"/>).</summary>
    public const decimal MaxBitrateKbps = TranscodeCatalog.MaxBitrateBps / 1000;

    /// <summary>Потолок стороны кадра в пикселях; числовое поле не даёт ввести больше.</summary>
    public const decimal MaxSizePixels = TranscodeCatalog.MaxSize;

    /// <summary>Значение стороны «посчитать по пропорции второй».</summary>
    private const float Ratio = -1;

    public const CodecType DefaultVideoCodec = CodecType.H264;

    public const CodecType DefaultAudioCodec = CodecType.AAC;
    public const int DefaultSampleRate = 48000;
    public const int DefaultChannels = 2;

    /// <summary>Масштаб по умолчанию, процентами: кадр как в источнике.</summary>
    public const int DefaultPercent = 100;

    /// <summary>Качество, близкое к тому, что берут кодировщики по умолчанию (crf/qp 23): им и
    /// стартует поле, чтобы выбор не начинался с пустого числа.</summary>
    public const int NeutralQuality = 55;

    /// <summary>Ходовые звуки одной кнопкой: качество слушают ушами, а не подбором четырёх полей.</summary>
    public static readonly AudioPreset SpeechPreset = new(CodecType.OPUS, 16_000, 1, 24);

    public static readonly AudioPreset MusicPreset = new(CodecType.AAC, 48_000, 2, 128);
    public static readonly AudioPreset HiFiPreset = new(CodecType.OPUS, 48_000, 2, 192);

    /// <summary>Ходовые доли источника, процентами; из них строится список выбора масштаба.</summary>
    public static IReadOnlyList<int> ScalePercents { get; } = [10, 25, 50, 75, 90, 100, 150, 200];

    /// <summary>Видеокодеки, которые сервер отдаёт хотя бы одним браузерным контейнером.</summary>
    public static IReadOnlyList<EnumChoice<CodecType>> VideoCodecChoices { get; } =
        TranscodeCatalog.VideoCodecs.Select(c => new EnumChoice<CodecType>(c, SourceConfigDisplay.GetCodecLabel(c)))
            .ToArray();

    /// <summary>Аудиокодеки того же рода доставки.</summary>
    public static IReadOnlyList<EnumChoice<CodecType>> AudioCodecChoices { get; } =
        TranscodeCatalog.AudioCodecs.Select(c => new EnumChoice<CodecType>(c, SourceConfigDisplay.GetCodecLabel(c)))
            .ToArray();

    /// <summary>Каналы: сервер делает только моно и стерео.</summary>
    public static IReadOnlyList<EnumChoice<int>> ChannelChoices { get; } =
    [
        new(1, "Моно"), new(2, "Стерео")
    ];

    /// <summary>Ходовые битрейты аудиокодека, кбит/с. Подсказка, а не ограничение: значение вне списка
    /// законно, и шаг добавит его, если оно уже стоит в канале.</summary>
    public static IReadOnlyList<int> BitrateLadderFor(CodecType codec)
    {
        return codec switch
        {
            CodecType.OPUS => [16, 24, 32, 48, 64, 96, 128, 192, 256],
            CodecType.AAC => [48, 64, 96, 128, 160, 192, 256, 320],
            CodecType.MP3 or CodecType.MP2 => [96, 112, 128, 160, 192, 256, 320],
            _ => []
        };
    }

    /// <summary>Как человек задаёт размер кадра.</summary>
    public static IReadOnlyList<EnumChoice<SizeMode>> SizeModeChoices { get; } =
    [
        new(SizeMode.Scale, "Масштаб"), new(SizeMode.Fixed, "Фиксированный")
    ];

    /// <summary>Как человек задаёт скорость потока; на проводе этой группировки нет -
    /// только <c>Bitrate</c>, <c>MaxBitrate</c> и <c>Quality</c>.</summary>
    public static IReadOnlyList<EnumChoice<BitrateMode>> BitrateModeChoices { get; } =
    [
        new(BitrateMode.Auto, "Автоматически"),
        new(BitrateMode.Variable, "Качество (VBR)"),
        new(BitrateMode.Constant, "Фиксированный битрейт (CBR)")
    ];

    /// <summary>Перекодирование вообще; false - источник идёт как есть (только demux).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTargets))]
    public partial bool Enabled { get; set; }

    /// <summary>Перекодировать видео (внутри <see cref="Enabled"/>).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTargets))]

    public partial bool VideoEnabled { get; set; } = false;

    [ObservableProperty] public partial CodecType VideoCodec { get; set; } = DefaultVideoCodec;

    /// <summary>Масштаб или фиксированный размер.</summary>
    [ObservableProperty]
    public partial SizeMode SizeMode { get; set; } = SizeMode.Scale;

    /// <summary>Масштаб всего кадра, процентами (для <see cref="SizeMode.Scale"/>).</summary>
    [ObservableProperty]
    public partial int? ScalePercent { get; set; } = DefaultPercent;

    /// <summary>Ширина кадра в пикселях (для <see cref="SizeMode.Fixed"/>); null - по пропорции высоты.</summary>
    [ObservableProperty]
    public partial int? FixedWidth { get; set; }

    /// <summary>Высота кадра в пикселях; null - по пропорции ширины.</summary>
    [ObservableProperty]
    public partial int? FixedHeight { get; set; }

    /// <summary>Как человек задаёт скорость потока; <see cref="Build"/> по режиму решает, что отправить.</summary>
    [ObservableProperty]
    public partial BitrateMode BitrateMode { get; set; } = BitrateMode.Auto;

    /// <summary>Целевой битрейт видео в кбит/с (для <see cref="BitrateMode.Constant"/>).</summary>
    [ObservableProperty]
    public partial int? VideoBitrateKbps { get; set; }

    /// <summary>Качество 0..100 (выше = лучше), для <see cref="BitrateMode.Variable"/>.</summary>
    [ObservableProperty]
    public partial int? VideoQuality { get; set; } = NeutralQuality;

    /// <summary>Перекодировать аудио.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTargets))]
    public partial bool AudioEnabled { get; set; } = false;

    [ObservableProperty] public partial CodecType AudioCodec { get; set; } = DefaultAudioCodec;

    /// <summary>Частота, Гц; вне списка кодека энкодер не откроется.</summary>
    [ObservableProperty]
    public partial int AudioSampleRate { get; set; } = DefaultSampleRate;

    /// <summary>Число каналов: больше двух сервер не делает.</summary>
    [ObservableProperty]
    public partial int AudioChannels { get; set; } = DefaultChannels;

    /// <summary>Целевой битрейт аудио в кбит/с; null - сервер подставит свой.</summary>
    [ObservableProperty]
    public partial int? AudioBitrateKbps { get; set; }

    /// <summary>Хотя бы одна дорожка включена - иначе включать перекодирование бессмысленно.</summary>
    public bool HasTargets => Enabled && (VideoEnabled || AudioEnabled);

    /// <summary>Выключает блок и возвращает серверные значения по умолчанию.</summary>
    public void Reset()
    {
        Load(null);
    }

    /// <summary>Набор звуковых параметров одной кнопкой; поля, которых пресет не касается, не трогает.</summary>
    public void Apply(AudioPreset preset)
    {
        AudioEnabled = true;
        AudioCodec = preset.Codec;
        AudioSampleRate = preset.SampleRate;
        AudioChannels = preset.Channels;
        AudioBitrateKbps = preset.BitrateKbps;
    }

    /// <summary>
    /// Разворачивает конфиг канала в черновик (null - «перекодирования нет»). Фильтры при этом
    /// теряются: <see cref="FilterConfig"/> на сервере пуст, и редактировать их шагам мастера нечем.
    /// </summary>
    public void Load(TranscodingConfig? config)
    {
        VideoTranscodeConfig? video = config?.Video;
        AudioTranscodeConfig? audio = config?.Audio;

        Enabled = video is not null || audio is not null;
        VideoEnabled = video is not null;
        VideoCodec = video?.Codec ?? DefaultVideoCodec;
        LoadSize(video);
        LoadRate(video);

        AudioEnabled = audio is not null;
        AudioCodec = audio?.Codec ?? DefaultAudioCodec;
        AudioSampleRate = audio is { SampleRate: > 0 } ? audio.SampleRate : DefaultSampleRate;
        AudioChannels = audio is { Channels: > 0 } ? audio.Channels : DefaultChannels;
        AudioBitrateKbps = FromBitsPerSecond(audio?.Bitrate);
    }

    /// <summary>Размер - из единиц сторон контракта: дробь - масштаб, пиксели - фиксированный размер,
    /// прочее - масштаб 100% (как в источнике). Разные масштабы по сторонам сводятся к одному - ширины.</summary>
    private void LoadSize(VideoTranscodeConfig? video)
    {
        SizeUnit w = TranscodeCatalog.Unit(video?.Width);
        SizeUnit h = TranscodeCatalog.Unit(video?.Height);

        if (w == SizeUnit.Scale || h == SizeUnit.Scale)
        {
            SizeMode = SizeMode.Scale;
            var scale = w == SizeUnit.Scale ? video!.Width!.Value : video!.Height!.Value;
            ScalePercent = TranscodeCatalog.ToPercent(scale);
            FixedWidth = null;
            FixedHeight = null;
            return;
        }

        if (w == SizeUnit.Pixels || h == SizeUnit.Pixels)
        {
            SizeMode = SizeMode.Fixed;
            ScalePercent = DefaultPercent;
            FixedWidth = w == SizeUnit.Pixels ? (int)Math.Round(video!.Width!.Value) : null;
            FixedHeight = h == SizeUnit.Pixels ? (int)Math.Round(video!.Height!.Value) : null;
            return;
        }

        SizeMode = SizeMode.Scale;
        ScalePercent = DefaultPercent;
        FixedWidth = null;
        FixedHeight = null;
    }

    /// <summary>Скорость - из тех же трёх чисел: качество - VBR, битрейт - CBR, пусто - решает кодировщик.
    /// Потолок прежних «переменных» потоков в упрощённой модели сводится к постоянному битрейту.</summary>
    private void LoadRate(VideoTranscodeConfig? video)
    {
        if (video?.Quality is { } quality)
        {
            BitrateMode = BitrateMode.Variable;
            VideoQuality = quality;
            VideoBitrateKbps = null;
            return;
        }

        if (video?.Bitrate is > 0)
        {
            BitrateMode = BitrateMode.Constant;
            VideoBitrateKbps = FromBitsPerSecond(video.Bitrate);
            VideoQuality = NeutralQuality;
            return;
        }

        BitrateMode = BitrateMode.Auto;
        VideoBitrateKbps = null;
        VideoQuality = NeutralQuality;
    }

    /// <summary>
    /// Конфиг для отправки на сервер; null, если перекодирование выключено или без дорожек. Вся
    /// разница версий - здесь: новый сервер получает дроби и качество, старому считаются пиксели и
    /// постоянный битрейт по фактическому размеру источника.
    /// </summary>
    public TranscodingConfig? Build(ServerTranscodeSupport support, int? sourceWidth = null, int? sourceHeight = null)
    {
        if (!HasTargets)
        {
            return null;
        }

        var (width, height) = ResolveSize(support, sourceWidth, sourceHeight);
        var (bitrate, maxBitrate, quality) = ResolveRate(support);

        return new TranscodingConfig
        {
            Video = VideoEnabled
                ? new VideoTranscodeConfig
                {
                    Codec = VideoCodec,
                    Width = width,
                    Height = height,
                    Bitrate = bitrate,
                    MaxBitrate = maxBitrate,
                    Quality = quality
                }
                : null,
            Audio = AudioEnabled
                ? new AudioTranscodeConfig
                {
                    Codec = AudioCodec,
                    SampleRate = AudioSampleRate,
                    Channels = AudioChannels,
                    Bitrate = ToBitsPerSecond(AudioBitrateKbps)
                }
                : null
        };
    }

    /// <summary>Намерение по размеру в единицах контракта (0 - источник, -1 - пропорция, 0..1 - доля,
    /// больше 1 - пиксели); по нему же строится предпросмотр на интерфейсе.</summary>
    public SizeF SizeIntent()
    {
        if (SizeMode == SizeMode.Scale)
        {
            if (ScalePercent is not { } percent || percent == DefaultPercent)
            {
                return new SizeF(0, 0);
            }

            var scale = (float)TranscodeCatalog.ToScale(percent);
            return new SizeF(scale, scale);
        }

        return new SizeF(FixedWidth is > 0 ? FixedWidth.Value : Ratio, FixedHeight is > 0 ? FixedHeight.Value : Ratio);
    }

    /// <summary>Во что намерение превратит кадр указанного размера - для предпросмотра на интерфейсе.
    /// Увеличение (масштаб больше 100%) считается в точные пиксели: на проводе дробь больше единицы
    /// неотличима от пикселей. null, если размер источника неизвестен.</summary>
    public Size? ResolveTarget(Size source)
    {
        if (SizeMode == SizeMode.Scale)
        {
            if (ScalePercent is not { } percent || percent == DefaultPercent)
            {
                return source; // как в источнике
            }

            return VideoSizePreview.Scale(source.Width, source.Height, TranscodeCatalog.ToScale(percent));
        }

        SizeF intent = SizeIntent();
        return VideoSizePreview.Resolve(source.Width, source.Height, intent.Width, intent.Height);
    }

    /// <summary>Намерение в то, что примет сервер: новый - дроби, старый - пиксели по размеру источника.</summary>
    private (double? Width, double? Height) ResolveSize(ServerTranscodeSupport support, int? sourceWidth,
        int? sourceHeight)
    {
        if (SizeMode == SizeMode.Scale)
        {
            return ResolveScale(support, sourceWidth, sourceHeight);
        }

        SizeF intent = SizeIntent();
        double width = intent.Width;
        double height = intent.Height;
        if (support.RelativeSize)
        {
            return (width, height);
        }

        // Старый сервер дроби и пропорцию не разберёт: считаем точные пиксели по фактическому размеру.
        if (sourceWidth is > 0 && sourceHeight is > 0
                               && VideoSizePreview.Resolve(sourceWidth.Value, sourceHeight.Value, width, height) is
                                   { } target)
        {
            return (target.Width, target.Height);
        }

        // Размер источника неизвестен: пиксели уходят как есть, всё остальное - «как в источнике».
        return (PixelsOrSource(width), PixelsOrSource(height));
    }

    /// <summary>Масштаб в то, что примет сервер. Уменьшение на новом сервере уходит дробью (сервер
    /// пересчитает его по живой дорожке); увеличение дробью не выразить - считаем точные пиксели по
    /// размеру источника, как и всё на старом сервере. Без размера источника увеличить вслепую нельзя -
    /// остаётся источник.</summary>
    private (double? Width, double? Height) ResolveScale(ServerTranscodeSupport support, int? sourceWidth,
        int? sourceHeight)
    {
        if (ScalePercent is not { } percent || percent == DefaultPercent)
        {
            return (0, 0); // как в источнике
        }

        double factor = TranscodeCatalog.ToScale(percent);
        if (support.RelativeSize && factor < 1)
        {
            return (factor, factor);
        }

        return VideoSizePreview.Scale(sourceWidth ?? 0, sourceHeight ?? 0, factor) is { } target
            ? (target.Width, target.Height)
            : (0, 0);
    }

    private static double? PixelsOrSource(double? value)
    {
        return TranscodeCatalog.Unit(value) == SizeUnit.Pixels ? value : 0;
    }

    /// <summary>Режим скорости в три числа контракта. CBR на новом сервере - потолок равен среднему
    /// (истинно постоянный поток); VBR старый сервер не умеет - отдаём решение кодировщику.</summary>
    private (int? Bitrate, int? MaxBitrate, int? Quality) ResolveRate(ServerTranscodeSupport support)
    {
        switch (BitrateMode)
        {
            case BitrateMode.Constant:
                var bps = ToBitsPerSecond(VideoBitrateKbps);
                return (bps, support.RateControl ? bps : null, null);
            case BitrateMode.Variable:
                return support.RateControl ? (null, null, VideoQuality) : (null, null, null);
            default:
                return (null, null, null);
        }
    }

    /// <summary>Ошибка всего блока - первая по порядку: пустой блок, потом видео, потом аудио.</summary>
    public string? Validate()
    {
        if (!Enabled)
        {
            return null;
        }

        // Включённый блок без единой дорожки - не настройка: сервер принял бы её как «ничего не делать».
        return HasTargets
            ? ValidateVideo() ?? ValidateAudio()
            : "Включите перекодирование видео или аудио - либо выключите блок целиком.";
    }

    private string? ValidateVideo()
    {
        if (!VideoEnabled)
        {
            return null;
        }

        if (!TranscodeCatalog.VideoCodecs.Contains(VideoCodec))
        {
            return $"Видео {SourceConfigDisplay.GetCodecLabel(VideoCodec)} сервер не отдаёт: "
                   + $"выберите один из {Labels(TranscodeCatalog.VideoCodecs)}.";
        }

        return ValidateSize() ?? ValidateRate();
    }

    /// <summary>Масштаб - процент в границах; фиксированный - заданные стороны в границах пикселей.
    /// Пустая сторона (пропорция) и нечётные пиксели - не ошибка: сервер ровняет их так же, как ffmpeg.</summary>
    private string? ValidateSize()
    {
        if (SizeMode == SizeMode.Scale)
        {
            return ScalePercent is >= TranscodeCatalog.MinPercent and <= TranscodeCatalog.MaxPercent
                ? null
                : $"Масштаб - от {TranscodeCatalog.MinPercent} до {TranscodeCatalog.MaxPercent}%.";
        }

        return ValidatePixels(FixedWidth, "Ширина") ?? ValidatePixels(FixedHeight, "Высота");
    }

    private static string? ValidatePixels(int? pixels, string name)
    {
        if (pixels is null)
        {
            return null;
        }

        if (pixels < 2)
        {
            return $"{name} - не меньше 2 пикселей.";
        }

        return pixels > TranscodeCatalog.MaxSize
            ? $"{name} - не больше {TranscodeCatalog.MaxSize} пикселей."
            : null;
    }

    /// <summary>Режим решает, какое число обязательно: пустое поле другого режима - не ошибка.</summary>
    private string? ValidateRate()
    {
        if (BitrateMode == BitrateMode.Constant)
        {
            if (VideoBitrateKbps is not > 0)
            {
                return "Укажите битрейт - или выберите «Качество» либо «Решает кодировщик».";
            }

            return VideoBitrateKbps > MaxBitrateKbps
                ? $"Битрейт не может превышать {MaxBitrateKbps} кбит/с."
                : null;
        }

        return BitrateMode == BitrateMode.Variable
               && VideoQuality is not (>= TranscodeCatalog.MinQuality and <= TranscodeCatalog.MaxQuality)
            ? $"Качество - число от {TranscodeCatalog.MinQuality} до {TranscodeCatalog.MaxQuality}."
            : null;
    }

    private string? ValidateAudio()
    {
        if (!AudioEnabled)
        {
            return null;
        }

        if (!TranscodeCatalog.AudioCodecs.Contains(AudioCodec))
        {
            return $"Аудио {SourceConfigDisplay.GetCodecLabel(AudioCodec)} сервер не отдаёт: "
                   + $"выберите один из {Labels(TranscodeCatalog.AudioCodecs)}.";
        }

        IReadOnlyList<int> rates = TranscodeCatalog.SampleRatesFor(AudioCodec);
        if (!rates.Contains(AudioSampleRate))
        {
            return $"{AudioSampleRate} Гц - не частота для {SourceConfigDisplay.GetCodecLabel(AudioCodec)}. "
                   + $"Допустимы: {string.Join(", ", rates)}.";
        }

        if (AudioChannels is < 1 or > TranscodeCatalog.MaxChannels)
        {
            return $"Число каналов - от 1 до {TranscodeCatalog.MaxChannels}.";
        }

        return ValidateBitrate(AudioBitrateKbps, "Битрейт");
    }

    /// <summary>Список кодеков одной строкой - для сообщения о значении, которое сервер не отдаёт.</summary>
    private static string Labels(IReadOnlyList<CodecType> codecs)
    {
        return string.Join(", ", codecs.Select(SourceConfigDisplay.GetCodecLabel));
    }

    private static string? ValidateBitrate(int? kbps, string name)
    {
        if (kbps is < 0)
        {
            return $"{name} не может быть отрицательным.";
        }

        return kbps > MaxBitrateKbps
            ? $"{name} не может превышать {MaxBitrateKbps} кбит/с."
            : null;
    }

    private static int? ToBitsPerSecond(int? kbps)
    {
        return kbps is > 0 ? kbps.Value * 1000 : null;
    }

    private static int? FromBitsPerSecond(int? bps)
    {
        return bps is > 0 ? bps.Value / 1000 : null;
    }
}

/// <summary>Как человек задаёт размер кадра.</summary>
public enum SizeMode
{
    /// <summary>Доля источника одним процентом на весь кадр.</summary>
    Scale,

    /// <summary>Ширина и высота в пикселях; пустая сторона считается по пропорции второй.</summary>
    Fixed
}

/// <summary>Как человек задаёт скорость потока; разбор чисел контракта - в <see cref="TranscodeCatalog.ControlOf"/>.</summary>
public enum BitrateMode
{
    /// <summary>Ничего не задано - решает кодировщик.</summary>
    Auto,

    /// <summary>Фиксированный битрейт (CBR): задаётся средний битрейт.</summary>
    Constant,

    /// <summary>Плавающий битрейт (VBR): задаётся качество.</summary>
    Variable
}

/// <summary>Что понимает сервер этого захода: дроби размера и управление скоростью появились не сразу.
/// Решение, во что сложить намерение, принимает <see cref="TranscodeDraft.Build"/>.</summary>
public readonly record struct ServerTranscodeSupport(bool RelativeSize, bool RateControl)
{
    /// <summary>Самый новый сервер: понимает и дроби, и управление скоростью.</summary>
    public static ServerTranscodeSupport Full => new(true, true);
}

/// <summary>
/// Готовый набор звуковых параметров. Отдельный тип, а не четыре значения в кнопке, потому что
/// пресет применяется целиком: половинчатое применение оставило бы кодек с чужой частотой.
/// </summary>
public sealed record AudioPreset(CodecType Codec, int SampleRate, int Channels, int? BitrateKbps);
