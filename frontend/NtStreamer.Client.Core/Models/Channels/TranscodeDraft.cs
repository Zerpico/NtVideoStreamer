using CommunityToolkit.Mvvm.ComponentModel;
using NtStreamer.Client.Core.Helpers;
using NtStreamer.SDK.Models;

namespace NtStreamer.Client.Core.Models.Channels;

/// <summary>
/// Черновик блока перекодирования. Размер кадра - намерение (доля источника, пиксели или пропорция
/// второй стороны), а в пиксели его переводит сервер: настоящий размер дорожки знает только он.
/// Пустое поле стороны - «как в источнике», пустой битрейт - «не задавать».</summary>
public sealed partial class TranscodeDraft : ObservableObject
{
    /// <summary>Потолок битрейта в кбит/с; в контракте - биты/с (<see cref="TranscodeCatalog.MaxBitrateBps"/>).</summary>
    public const decimal MaxBitrateKbps = TranscodeCatalog.MaxBitrateBps / 1000;

    /// <summary>Потолок стороны кадра в пикселях; числовое поле не даёт ввести больше.</summary>
    public const decimal MaxSizePixels = TranscodeCatalog.MaxSize;

    /// <summary>Значение стороны «посчитать по пропорции второй».</summary>
    public const double Ratio = -1;

    public const CodecType DefaultVideoCodec = CodecType.H264;

    public const CodecType DefaultAudioCodec = CodecType.AAC;
    public const int DefaultSampleRate = 48000;
    public const int DefaultChannels = 2;

    /// <summary>Качество, близкое к тому, что берут кодировщики по умолчанию (crf/qp 23): им и
    /// стартует поле, чтобы выбор не начинался с пустого числа.</summary>
    public const int NeutralQuality = 55;

    /// <summary>Ходовые звуки одной кнопкой: качество слушают ушами, а не подбором четырёх полей.</summary>
    public static readonly AudioPreset SpeechPreset = new(CodecType.OPUS, 16_000, 1, 24);
    public static readonly AudioPreset MusicPreset = new(CodecType.AAC, 48_000, 2, 128);
    public static readonly AudioPreset HiFiPreset = new(CodecType.OPUS, 48_000, 2, 192);

    /// <summary>Ходовые доли источника; список выбора строится по ним.</summary>
    private static readonly int[] Percents = [10, 25, 50, 75, 90, 100, 150, 200];

    /// <summary>Доли источника для режима «Масштаб», включая два служебных значения.</summary>
    public static IReadOnlyList<EnumChoice<double>> ScaleChoices { get; } =
    [
        new(0, "Как в источнике"),
        new(Ratio, "По пропорции"),
        .. Percents.Select(p => new EnumChoice<double>(TranscodeCatalog.ToScale(p), $"{p} %"))
    ];

    /// <summary>Чем задать сторону в режиме «Фиксированный».</summary>
    public static IReadOnlyList<EnumChoice<SizeSide>> SideChoices { get; } =
    [
        new(SizeSide.Source, "Как в источнике"),
        new(SizeSide.Ratio, "По пропорции"),
        new(SizeSide.Pixels, "Пикселями"),
    ];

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
    public static IReadOnlyList<int> BitrateLadderFor(CodecType codec) => codec switch
    {
        CodecType.OPUS => [16, 24, 32, 48, 64, 96, 128, 192, 256],
        CodecType.AAC => [48, 64, 96, 128, 160, 192, 256, 320],
        CodecType.MP3 or CodecType.MP2 => [96, 112, 128, 160, 192, 256, 320],
        _ => []
    };

    /// <summary>Способы задать размер; порядок - как в списке выбора.</summary>
    public static IReadOnlyList<EnumChoice<bool>> ModeChoices { get; } =
    [
        new(false, "Фиксированный"), new(true, "Масштаб")
    ];

    /// <summary>Как человек группирует три числа скорости; на проводе такой группировки нет -
    /// только <c>Bitrate</c>, <c>MaxBitrate</c> и <c>Quality</c>.</summary>
    public static IReadOnlyList<EnumChoice<RateControl>> ControlChoices { get; } =
    [
        new(RateControl.Automatic, "Решает кодировщик"),
        new(RateControl.Average, "Средний битрейт"),
        new(RateControl.Constant, "Постоянный битрейт"),
        new(RateControl.Capped, "Переменный с потолком"),
        new(RateControl.Quality, "Качество (0..100)"),
    ];

    /// <summary>Перекодирование вообще; false - источник идёт как есть (только demux).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTargets))]
    public partial bool Enabled { get; set; }

    /// <summary>Перекодировать видео (внутри <see cref="Enabled"/>).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTargets))]
    public partial bool VideoEnabled { get; set; } = true;

    [ObservableProperty]
    public partial CodecType VideoCodec { get; set; } = DefaultVideoCodec;

    /// <summary>Группировка для человека: доли или пиксели. На проводе её - стороны всегда дроби.</summary>
    [ObservableProperty]
    public partial bool RelativeMode { get; set; }

    /// <summary>Целевая ширина, как в контракте: 0 - источник, -1 - пропорция, 0..1 - доля, больше 1 - пиксели.</summary>
    [ObservableProperty]
    public partial double? VideoWidth { get; set; }

    /// <summary>Целевая высота; значения те же, что у <see cref="VideoWidth"/>.</summary>
    [ObservableProperty]
    public partial double? VideoHeight { get; set; }

    /// <summary>Целевой битрейт видео в кбит/с; null - как у кодировщика.</summary>
    [ObservableProperty]
    public partial int? VideoBitrateKbps { get; set; }

    /// <summary>Потолок битрейта в кбит/с; на проводе уходит только в режиме «с потолком».</summary>
    [ObservableProperty]
    public partial int? VideoMaxBitrateKbps { get; set; }

    /// <summary>Качество 0..100 (выше = лучше); на проводе уходит только в режиме качества.</summary>
    [ObservableProperty]
    public partial int? VideoQuality { get; set; }

    /// <summary>Группировка тех же трёх чисел для человека. На проводе её нет: <see cref="Build"/>
    /// по режиму решает, что отправить, а <see cref="Load"/> выводит группу из значений.</summary>
    [ObservableProperty]
    public partial RateControl RateMode { get; set; }

    /// <summary>Перекодировать аудио.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTargets))]
    public partial bool AudioEnabled { get; set; } = true;

    [ObservableProperty]
    public partial CodecType AudioCodec { get; set; } = DefaultAudioCodec;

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
    public void Reset() => Load(null);

    /// <summary>Набор звуковых параметров одной кнопкой; поля, которых пресет не касается, не трогает.</summary>
    public void Apply(AudioPreset preset)
    {
        AudioEnabled = true;
        AudioCodec = preset.Codec;
        AudioSampleRate = preset.SampleRate;
        AudioChannels = preset.Channels;
        AudioBitrateKbps = preset.BitrateKbps;
    }

    /// <summary>Запоминает группировку и подводит к ней числа: лишние стираются, живёт только
    /// битрейт под качеством - поле скрыто, но ввод не потерян.</summary>
    public void UseControl(RateControl mode)
    {
        RateMode = mode;
        switch (mode)
        {
            case RateControl.Automatic:
                VideoBitrateKbps = null;
                VideoMaxBitrateKbps = null;
                VideoQuality = null;
                break;
            case RateControl.Average:
                VideoMaxBitrateKbps = null;
                VideoQuality = null;
                break;
            case RateControl.Constant:
                // Потолок равен среднему - Build выведет его сам, а хранящаяся пара разъехалась
                // бы первой же правкой битрейта.
                VideoMaxBitrateKbps = null;
                VideoQuality = null;
                break;
            case RateControl.Capped:
                // Потолок не выше среднего - не переменный поток: подводим к ходовому запасу,
                // чтобы выбор сразу становился настройкой, а не пустым полем.
                if (VideoBitrateKbps is { } kbps && !(VideoMaxBitrateKbps > kbps))
                {
                    VideoMaxBitrateKbps = kbps + Math.Max(kbps / 2, 250);
                }

                VideoQuality = null;
                break;
            case RateControl.Quality:
                VideoQuality ??= NeutralQuality;
                break;
        }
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

        // Режим только выводится: на проводе его нет, и доли однозначно указывают на «Масштаб».
        RelativeMode = TranscodeCatalog.Unit(video?.Width) == SizeUnit.Scale
            || TranscodeCatalog.Unit(video?.Height) == SizeUnit.Scale;
        VideoWidth = video?.Width;
        VideoHeight = video?.Height;
        VideoBitrateKbps = FromBitsPerSecond(video?.Bitrate);
        VideoMaxBitrateKbps = FromBitsPerSecond(video?.MaxBitrate);
        VideoQuality = video?.Quality;

        // Группировка только выводится, как и у размера: на проводе её нет.
        RateMode = TranscodeCatalog.ControlOf(video?.Bitrate, video?.MaxBitrate, video?.Quality);

        AudioEnabled = audio is not null;
        AudioCodec = audio?.Codec ?? DefaultAudioCodec;
        AudioSampleRate = audio is { SampleRate: > 0 } ? audio.SampleRate : DefaultSampleRate;
        AudioChannels = audio is { Channels: > 0 } ? audio.Channels : DefaultChannels;
        AudioBitrateKbps = FromBitsPerSecond(audio?.Bitrate);
    }

    /// <summary>Конфиг для отправки на сервер; null, если перекодирование выключено или без дорожек.</summary>
    public TranscodingConfig? Build()
    {
        if (!HasTargets)
        {
            return null;
        }

        // Режим решает, какие из трёх чисел уйдут на сервер: прочие остаются в черновике -
        // возврат к прежнему режиму сохраняет ввод.
        int? average = RateMode is RateControl.Average or RateControl.Constant or RateControl.Capped
            ? ToBitsPerSecond(VideoBitrateKbps)
            : null;
        int? ceiling = RateMode switch
        {
            RateControl.Constant => average,
            RateControl.Capped => ToBitsPerSecond(VideoMaxBitrateKbps),
            _ => null
        };

        return new TranscodingConfig
        {
            Video = VideoEnabled
                ? new VideoTranscodeConfig
                {
                    Codec = VideoCodec,
                    Width = VideoWidth,
                    Height = VideoHeight,
                    Bitrate = average,
                    MaxBitrate = ceiling,
                    Quality = RateMode == RateControl.Quality ? VideoQuality : null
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

    /// <summary>Ошибка всего блока - первая по порядку: пустой блок, потом видео, потом аудио.</summary>
    public string? Validate()
    {
        if (!Enabled)
        {
            return null;
        }

        // Включённый блок без единой дорожки - не настройка: сервер принял бы её как «ничего не делать».
        return HasTargets ? ValidateVideo() ?? ValidateAudio()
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

        return ValidateSide(VideoWidth, "Ширина")
               ?? ValidateSide(VideoHeight, "Высота")
               ?? ValidateBitrate(VideoBitrateKbps, "Битрейт")
               ?? ValidateBitrate(VideoMaxBitrateKbps, "Потолок битрейта")
               ?? ValidateRate();
    }

    /// <summary>Режим решает, какие числа обязательны: число, оставшееся от другого режима, -
    /// не ошибка, <see cref="Build"/> его не отправит.</summary>
    private string? ValidateRate()
    {
        if (RateMode is RateControl.Constant or RateControl.Capped && VideoBitrateKbps is not > 0)
        {
            return "Укажите битрейт - или выберите режим «Решает кодировщик».";
        }

        if (RateMode == RateControl.Capped && !(VideoMaxBitrateKbps > VideoBitrateKbps))
        {
            return "Потолок битрейта - число больше среднего.";
        }

        return RateMode == RateControl.Quality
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

    /// <summary>Спорны доля и пиксели; «как в источнике» и пропорция понимается всегда. Нечётные
    /// пиксели - не ошибка: сервер ровняет их так же, как ffmpeg.</summary>
    private static string? ValidateSide(double? value, string name) => TranscodeCatalog.Unit(value) switch
    {
        SizeUnit.Scale when value is < TranscodeCatalog.MinScale or > TranscodeCatalog.MaxScale
            => $"{name} - доля от источника только от {TranscodeCatalog.MinPercent} до {TranscodeCatalog.MaxPercent}%.",
        SizeUnit.Pixels when value > TranscodeCatalog.MaxSize
            => $"{name} - не больше {TranscodeCatalog.MaxSize} пикселей.",
        _ => null
    };

    /// <summary>Список кодеков одной строкой - для сообщения о значении, которое сервер не отдаёт.</summary>
    private static string Labels(IReadOnlyList<CodecType> codecs) =>
        string.Join(", ", codecs.Select(SourceConfigDisplay.GetCodecLabel));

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

    private static int? ToBitsPerSecond(int? kbps) => kbps is > 0 ? kbps.Value * 1000 : null;

    private static int? FromBitsPerSecond(int? bps) => bps is > 0 ? bps.Value / 1000 : null;
}

/// <summary>Чем человек задаёт сторону кадра в режиме «Фиксированный».</summary>
public enum SizeSide
{
    /// <summary>Размер источника.</summary>
    Source,

    /// <summary>По пропорции второй стороны.</summary>
    Ratio,

    /// <summary>Свои пиксели - значение вводит числовое поле.</summary>
    Pixels,
}

/// <summary>
/// Готовый набор звуковых параметров. Отдельный тип, а не четыре значения в кнопке, потому что
/// пресет применяется целиком: половинчатое применение оставило бы кодек с чужой частотой.
/// </summary>
public sealed record AudioPreset(CodecType Codec, int SampleRate, int Channels, int? BitrateKbps);
