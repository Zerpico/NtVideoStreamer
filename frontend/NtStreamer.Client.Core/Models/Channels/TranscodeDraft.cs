using CommunityToolkit.Mvvm.ComponentModel;
using NtStreamer.Client.Core.Helpers;
using NtStreamer.SDK.Models;

namespace NtStreamer.Client.Core.Models.Channels;

/// <summary>
/// Черновик блока перекодирования. Как и на сервере, «не задано» означает «как в источнике» для
/// ширины/высоты; битрейт так не работает - пустое поле оставляет кодировщику его собственный
/// стандарт, а для аудио подставляет 128 кбит/с. <see cref="VideoEnabled"/> и
/// <see cref="AudioEnabled"/> решают, существует ли дорожка целиком.
/// Битрейт хранится в кбит/с - в тех же единицах его вводит пользователь, - и пересчитывается в
/// бит/с только в <see cref="Build"/>.
/// </summary>
public sealed partial class TranscodeDraft : ObservableObject
{
    /// <remarks>
    /// Границы объявлены как <see cref="decimal"/>, а не <see cref="int"/>: ими же задаётся
    /// <c>Minimum</c>/<c>Maximum</c> контрола <c>NumericUpDown</c>, а тот оперирует десятичными.
    /// Печатаются они без дробной части («от 1 до 2»), поэтому сообщения об ошибках от типа не зависят.
    /// </remarks>
    public const decimal MaxChannels = 2;
    public const decimal MaxBitrateKbps = 100_000;
    public const decimal MinSampleRate = 8000;
    public const decimal MaxSampleRate = 192_000;

    /// <summary>Значения по умолчанию, совпадающие с серверными.</summary>
    public const CodecType DefaultVideoCodec = CodecType.H264;

    public const CodecType DefaultAudioCodec = CodecType.AAC;
    public const int DefaultSampleRate = 48000;
    public const int DefaultChannels = 2;

    /// <summary>
    /// Кодеки, которые сервер перекодирует И отдаёт в fMP4 и WebM (<c>TrackFactory</c> ∩
    /// <c>StreamCodecCatalog</c>). Остальные кодируемые (VVC, MPEG-*, MJPEG, PCM, ADPCM, GSM) уходят
    /// только в RTSP, а AV1, FLAC, AC3 и EAC3 сервер молча пропускает мимо транскодера - поэтому
    /// списка нет в перечислении и он задаётся здесь явно.
    /// </summary>
    public static readonly IReadOnlyList<CodecType> SupportedVideoCodecs =
    [
        CodecType.H264, CodecType.HEVC, CodecType.VP8, CodecType.VP9
    ];

    /// <summary>Аудиокодеки, доставляемые в обоих браузерных контейнерах; см. <see cref="SupportedVideoCodecs"/>.</summary>
    public static readonly IReadOnlyList<CodecType> SupportedAudioCodecs =
    [
        CodecType.AAC, CodecType.MP3, CodecType.MP2, CodecType.OPUS
    ];

    /// <summary>Видеокодеки для списка выбора.</summary>
    public static IReadOnlyList<EnumChoice<CodecType>> VideoCodecChoices { get; } =
        SupportedVideoCodecs.Select(c => new EnumChoice<CodecType>(c, SourceConfigDisplay.GetCodecLabel(c)))
            .ToArray();

    /// <summary>Аудиокодеки для списка выбора.</summary>
    public static IReadOnlyList<EnumChoice<CodecType>> AudioCodecChoices { get; } =
        SupportedAudioCodecs.Select(c => new EnumChoice<CodecType>(c, SourceConfigDisplay.GetCodecLabel(c)))
            .ToArray();

    /// <summary>
    /// Частоты, которые примет энкодер этого кодека. Ввод другой частоты сервер не отклоняет:
    /// <c>avcodec_open2</c> падает, дорожка молча идёт как есть, и канал начинает отдавать исходный
    /// кодек вместо запрошенного. Поэтому частота проверяется по этому списку, а не по границам.
    /// </summary>
    public static IReadOnlyList<int> SampleRatesFor(CodecType codec)
    {
        int[] rates = codec switch
        {
            // Таблица частот AAC AudioSpecificConfig (TrackFactory.BuildAudioSpecificConfig).
            CodecType.AAC => [7350, 8000, 11_025, 12_000, 16_000, 22_050, 24_000, 32_000, 44_100, 48_000,
                64_000, 88_200, 96_000],
            // Слои III и II делят один набор (ISO 11172-3 / 13818-3).
            CodecType.MP3 or CodecType.MP2 => [8000, 11_025, 12_000, 16_000, 22_050, 24_000, 32_000,
                44_100, 48_000],
            // Libopus принимает только эти пять и ресемплирует остальное сам.
            CodecType.OPUS => [8000, 12_000, 16_000, 24_000, 48_000],
            _ => []
        };

        return rates;
    }

    /// <summary>Включено ли перекодирование вообще; false - источник идёт как есть (только demux).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTargets))]
    public partial bool Enabled { get; set; }

    /// <summary>Перекодировать ли видео (внутри <see cref="Enabled"/>).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTargets))]
    public partial bool VideoEnabled { get; set; } = true;

    [ObservableProperty]
    public partial CodecType VideoCodec { get; set; } = DefaultVideoCodec;

    /// <summary>Целевая ширина; null - как в источнике.</summary>
    [ObservableProperty]
    public partial int? VideoWidth { get; set; }

    /// <summary>Целевая высота; null - как в источнике.</summary>
    [ObservableProperty]
    public partial int? VideoHeight { get; set; }

    /// <summary>Целевой видеобитрейт в кбит/с; null - как в источнике.</summary>
    [ObservableProperty]
    public partial int? VideoBitrateKbps { get; set; }

    /// <summary>Перекодировать ли аудио (внутри <see cref="Enabled"/>).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTargets))]
    public partial bool AudioEnabled { get; set; } = true;

    [ObservableProperty]
    public partial CodecType AudioCodec { get; set; } = DefaultAudioCodec;

    [ObservableProperty]
    public partial int AudioSampleRate { get; set; } = DefaultSampleRate;

    [ObservableProperty]
    public partial int AudioChannels { get; set; } = DefaultChannels;

    /// <summary>Целевой аудиобитрейт в кбит/с; null - как в источнике.</summary>
    [ObservableProperty]
    public partial int? AudioBitrateKbps { get; set; }

    /// <summary>Хотя бы одна дорожка включена - иначе включать перекодирование бессмысленно.</summary>
    public bool HasTargets => Enabled && (VideoEnabled || AudioEnabled);

    /// <summary>Выключает блок и возвращает серверные значения по умолчанию.</summary>
    public void Reset()
    {
        Load(null);
    }

    /// <summary>
    /// Разворачивает конфиг канала в черновик (null - «перекодирования нет»).
    /// Фильтры при этом теряются: <see cref="FilterConfig"/> на сервере пуст, и редактировать их
    /// шагам мастера нечем.
    /// </summary>
    public void Load(TranscodingConfig? config)
    {
        VideoTranscodeConfig? video = config?.Video;
        AudioTranscodeConfig? audio = config?.Audio;

        Enabled = video is not null || audio is not null;
        VideoEnabled = video is not null;
        VideoCodec = video?.Codec ?? DefaultVideoCodec;
        VideoWidth = video?.Width;
        VideoHeight = video?.Height;
        VideoBitrateKbps = FromBitsPerSecond(video?.Bitrate);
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

        VideoTranscodeConfig? video = VideoEnabled
            ? new VideoTranscodeConfig
            {
                Codec = VideoCodec,
                Width = VideoWidth is > 0 ? VideoWidth : null,
                Height = VideoHeight is > 0 ? VideoHeight : null,
                Bitrate = ToBitsPerSecond(VideoBitrateKbps)
            }
            : null;

        AudioTranscodeConfig? audio = AudioEnabled
            ? new AudioTranscodeConfig
            {
                Codec = AudioCodec,
                SampleRate = AudioSampleRate > 0 ? AudioSampleRate : DefaultSampleRate,
                Channels = AudioChannels > 0 ? AudioChannels : DefaultChannels,
                Bitrate = ToBitsPerSecond(AudioBitrateKbps)
            }
            : null;

        return new TranscodingConfig { Video = video, Audio = audio };
    }

    /// <summary>
    /// Проверка межполевых правил, которые нельзя выразить атрибутом на одном поле: разрешение
    /// задаётся парой чётных сторон, частота зависит от выбранного аудиокодека, а пустое значение -
    /// это «не задавать», а не ноль.
    /// </summary>
    public string? Validate()
    {
        if (!Enabled)
        {
            return null;
        }

        if (!VideoEnabled && !AudioEnabled)
        {
            return "Включите перекодирование видео или аудио - либо выключите блок целиком.";
        }

        // Конфиг канала мог прийти и от другого клиента: кодек вне списка сервер не отклоняет, а
        // молча отдаёт дорожку как есть. Поэтому такое значение - ошибка, а не подстановка.
        if (VideoEnabled && !SupportedVideoCodecs.Contains(VideoCodec))
        {
            return $"Видео {SourceConfigDisplay.GetCodecLabel(VideoCodec)} сервер не отдаёт: "
                   + $"выберите один из {Labels(SupportedVideoCodecs)}.";
        }

        if (AudioEnabled && !SupportedAudioCodecs.Contains(AudioCodec))
        {
            return $"Аудио {SourceConfigDisplay.GetCodecLabel(AudioCodec)} сервер не отдаёт: "
                   + $"выберите один из {Labels(SupportedAudioCodecs)}.";
        }

        if (VideoEnabled)
        {
            if (VideoWidth is < 0 || VideoHeight is < 0)
            {
                return "Разрешение не может быть отрицательным.";
            }

            if (VideoWidth is null != VideoHeight is null)
            {
                return "Укажите ширину и высоту вместе или оставьте оба поля пустыми.";
            }

            // Те же 4:2:0, что и у генератора: на нечётной стороне энкодер не открывается, и
            // дорожка молча ушла бы в исходном кодеке. Пустая пара - не нечётная.
            if (VideoWidth is { } width && width % 2 != 0 ||
                VideoHeight is { } height && height % 2 != 0)
            {
                return "Ширина и высота должны быть чётными - кадр кодируется в 4:2:0.";
            }

            string? videoBitrate = ValidateBitrate(VideoBitrateKbps);
            if (videoBitrate is not null)
            {
                return videoBitrate;
            }
        }

        if (AudioEnabled)
        {
            IReadOnlyList<int> rates = SampleRatesFor(AudioCodec);
            if (!rates.Contains(AudioSampleRate))
            {
                return $"{AudioSampleRate} Гц - не частота для {SourceConfigDisplay.GetCodecLabel(AudioCodec)}. "
                       + $"Допустимы: {string.Join(", ", rates)}.";
            }

            if (AudioChannels is < 1 or > (int)MaxChannels)
            {
                return $"Число каналов - от 1 до {(int)MaxChannels}.";
            }

            string? audioBitrate = ValidateBitrate(AudioBitrateKbps);
            if (audioBitrate is not null)
            {
                return audioBitrate;
            }
        }

        return null;
    }

    /// <summary>Список кодеков одной строкой - для сообщений о значении, которое сервер не отдаёт.</summary>
    private static string Labels(IReadOnlyList<CodecType> codecs) =>
        string.Join(", ", codecs.Select(SourceConfigDisplay.GetCodecLabel));

    private static string? ValidateBitrate(int? kbps)
    {
        if (kbps is < 0)
        {
            return "Битрейт не может быть отрицательным.";
        }

        if (kbps > MaxBitrateKbps)
        {
            return $"Битрейт не может превышать {MaxBitrateKbps} кбит/с.";
        }

        return null;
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
