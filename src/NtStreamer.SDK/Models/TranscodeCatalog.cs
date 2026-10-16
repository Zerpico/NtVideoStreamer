namespace NtStreamer.SDK.Models;

/// <summary>
/// Что имеет смысл просить у транскодера: наборы кодеков, частоты, границы значений и разбор значений
/// стороны кадра. Общий для сервера и клиентов источник этих правил.
/// </summary>
public static class TranscodeCatalog
{
    /// <summary>Меньшая доля от источника, процентами.</summary>
    public const int MinPercent = 1;

    /// <summary>Большая доля от источника, процентами: дальше апскейл не про качество, а про опечатку.</summary>
    public const int MaxPercent = 400;

    /// <summary>То же, что <see cref="MinPercent"/>, в тех единицах, что хранит контракт.</summary>
    public const double MinScale = MinPercent / 100.0;

    /// <summary>То же, что <see cref="MaxPercent"/>, в тех единицах, что хранит контракт.</summary>
    public const double MaxScale = MaxPercent / 100.0;

    /// <summary>Больше этой стороны кадра <c>avcodec_open2</c> не открывается.</summary>
    public const int MaxSize = 8192;

    /// <summary>Больше двух каналов сервер не делает.</summary>
    public const int MaxChannels = 2;

    /// <summary>Верхняя граница битрейта в бит/с (100 Мбит/с) - защита от опечатки в поле.</summary>
    public const int MaxBitrateBps = 100_000_000;

    /// <summary>Худшее качество на шкале 0..100.</summary>
    public const int MinQuality = 0;

    /// <summary>Лучшее качество на шкале 0..100.</summary>
    public const int MaxQuality = 100;

    /// <summary>Видеокодеки, которые сервер отдаёт хотя бы одним браузерным контейнером.</summary>
    public static IReadOnlyList<CodecType> VideoCodecs { get; } =
    [
        CodecType.H264, CodecType.HEVC, CodecType.VP8, CodecType.VP9
    ];

    /// <summary>Аудиокодеки того же рода доставки; см. <see cref="VideoCodecs"/>.</summary>
    public static IReadOnlyList<CodecType> AudioCodecs { get; } =
    [
        CodecType.AAC, CodecType.MP3, CodecType.MP2, CodecType.OPUS
    ];

    /// <summary>Частоты, которые примет энкодер этого кодека; другую сервер не отклоняет - дорожка
    /// молча идёт как есть.</summary>
    public static IReadOnlyList<int> SampleRatesFor(CodecType codec)
    {
        return codec switch
        {
            // Таблица частот AAC AudioSpecificConfig (TrackFactory.BuildAudioSpecificConfig).
            CodecType.AAC =>
            [
                7350, 8000, 11_025, 12_000, 16_000, 22_050, 24_000, 32_000, 44_100, 48_000,
                64_000, 88_200, 96_000
            ],
            // Слои III и II делят один набор (ISO 11172-3 / 13818-3).
            CodecType.MP3 or CodecType.MP2 =>
            [
                8000, 11_025, 12_000, 16_000, 22_050, 24_000, 32_000,
                44_100, 48_000
            ],
            // Libopus принимает только эти пять и ресемплирует остальное сам.
            CodecType.OPUS => [8000, 12_000, 16_000, 24_000, 48_000],
            _ => []
        };
    }

    /// <summary>Процент - долью источника, как её хранит контракт (<see cref="VideoTranscodeConfig.Width"/>).</summary>
    public static double ToScale(int percent)
    {
        return percent / 100.0;
    }

    /// <summary>Доллю источника - процентами, как их показывает интерфейс.</summary>
    public static int ToPercent(double scale)
    {
        return (int)Math.Round(scale * 100);
    }

    /// <summary>Какой смысл сервер придаёт значению стороны кадра.</summary>
    public static SizeUnit Unit(double? value)
    {
        // Не число - то же, что не задано: ни доли, ни пикселей из него не выйдет.
        if (value is not { } pixels || !double.IsFinite(pixels) || pixels == 0)
        {
            return SizeUnit.Source;
        }

        return pixels switch
        {
            < 0 => SizeUnit.Ratio,
            <= 1 => SizeUnit.Scale,
            _ => SizeUnit.Pixels
        };
    }

    /// <summary>Какой смысл сервер придаёт паре битрейт/потолок и качеству - то же читает интерфейс.</summary>
    public static RateControl ControlOf(int? bitrate, int? maxBitrate, int? quality)
    {
        if (quality is not null)
        {
            return RateControl.Quality;
        }

        // Потолок без среднего кодировщик игнорирует (гейт average > 0 в EncoderFactory.ApplyRateControl),
        // поэтому и читается он так же: это «решает кодировщик», а не переменный поток с потолком.
        if (bitrate is not > 0)
        {
            return RateControl.Automatic;
        }

        if (maxBitrate is > 0)
        {
            return maxBitrate <= bitrate ? RateControl.Constant : RateControl.Capped;
        }

        return RateControl.Average;
    }
}

/// <summary>Смысл значения стороны кадра в <see cref="VideoTranscodeConfig"/>; правила чтения держит
/// ещё и серверный <c>VideoSizeResolver</c>.</summary>
public enum SizeUnit
{
    /// <summary>Пусто, 0 или не число - размер источника.</summary>
    Source,

    /// <summary>Отрицательное - посчитать по пропорции второй стороны.</summary>
    Ratio,

    /// <summary>От 0 до 1 - доля источника.</summary>
    Scale,

    /// <summary>Больше 1 - точные пиксели.</summary>
    Pixels
}

/// <summary>Регулировка скорости потока; разбор полей - в <see cref="TranscodeCatalog.ControlOf"/>.</summary>
public enum RateControl
{
    /// <summary>Ничего не задано - решает кодировщик.</summary>
    Automatic,

    /// <summary>Только средний битрейт: пики не ограничены.</summary>
    Average,

    /// <summary>Потолок равен среднему - поток постоянный.</summary>
    Constant,

    /// <summary>Потолок выше среднего - переменный поток внутри потолка.</summary>
    Capped,

    /// <summary>Задано качество; битрейт при этом не читается.</summary>
    Quality
}
