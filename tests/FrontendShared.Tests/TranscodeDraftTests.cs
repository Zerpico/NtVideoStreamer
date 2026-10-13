using FluentAssertions;
using NtStreamer.Client.Core.Models.Channels;
using NtStreamer.SDK.Models;

namespace FrontendShared.Tests;

/// <summary>
/// Черновик перекодирования: круг контракта туда-обратно, единицы измерения, правила, которые
/// сервер не проверяет, и списки выбора, защищающие от молчаливого passthrough.
/// </summary>
/// <remarks>
/// Сервер не отклоняет ни одну из этих ошибок: <c>TranscoderFactory</c> ловит любое исключение
/// создания транскодера и отдаёт дорожку как есть, поэтому проверка здесь - единственное место,
/// где пользователь узнаёт, что его настройка не применится.
/// </remarks>
public class TranscodeDraftTests
{
    [Fact]
    public void Build_ReturnsNull_WhileTheBlockIsOff()
    {
        TranscodeDraft draft = new() { Enabled = false, VideoWidth = 1280, VideoHeight = 720 };

        // Выключенный блок - это «файл идёт как есть», а не «перекодируй в пустые значения».
        draft.Build().Should().BeNull();
        draft.Validate().Should().BeNull();
    }

    [Fact]
    public void Build_ReturnsNull_WhenEnabledButNoTrackWasChosen()
    {
        TranscodeDraft draft = new() { Enabled = true, VideoEnabled = false, AudioEnabled = false };

        draft.HasTargets.Should().BeFalse();
        draft.Build().Should().BeNull();
    }

    [Fact]
    public void Validate_CatchesEnabledBlockWithoutTracks()
    {
        TranscodeDraft draft = new() { Enabled = true, VideoEnabled = false, AudioEnabled = false };

        draft.Validate().Should().Be(
            "Включите перекодирование видео или аудио - либо выключите блок целиком.");
    }

    [Fact]
    public void Build_KeepsASingleTrackAlone()
    {
        // Одностороннее перекодирование сервер принимает: блоки независимы (TranscoderFactory).
        TranscodeDraft onlyVideo = new()
        {
            Enabled = true, VideoEnabled = true, AudioEnabled = false,
            VideoCodec = CodecType.VP9, VideoWidth = 640, VideoHeight = 360
        };

        TranscodingConfig? video = onlyVideo.Build();
        video!.Video.Should().NotBeNull();
        video.Audio.Should().BeNull();

        TranscodeDraft onlyAudio = new()
        {
            Enabled = true, VideoEnabled = false, AudioEnabled = true, AudioCodec = CodecType.OPUS
        };

        TranscodingConfig? audio = onlyAudio.Build();
        audio!.Video.Should().BeNull();
        audio.Audio.Should().NotBeNull();
    }

    [Fact]
    public void Build_Load_RoundTripsEveryField()
    {
        TranscodeDraft draft = new()
        {
            Enabled = true,
            VideoEnabled = true,
            VideoCodec = CodecType.HEVC,
            VideoWidth = 1280,
            VideoHeight = 720,
            RateMode = RateControl.Average,
            VideoBitrateKbps = 2500,
            AudioEnabled = true,
            AudioCodec = CodecType.MP3,
            AudioSampleRate = 44_100,
            AudioChannels = 1,
            AudioBitrateKbps = 128
        };

        TranscodingConfig? config = draft.Build();
        TranscodeDraft restored = new();
        restored.Load(config);

        restored.Should().BeEquivalentTo(draft);
    }

    [Fact]
    public void Build_ConvertsKbpsToBitsPerSecond()
    {
        TranscodeDraft draft = new()
        {
            Enabled = true, VideoEnabled = true, AudioEnabled = true,
            RateMode = RateControl.Average, VideoBitrateKbps = 2500, AudioBitrateKbps = 128
        };

        TranscodingConfig? config = draft.Build();

        // Пользователь думает в кбит/с, контракт говорит в бит/с: пересчёт живёт только здесь.
        config!.Video!.Bitrate.Should().Be(2_500_000);
        config.Audio!.Bitrate.Should().Be(128_000);
    }

    [Fact]
    public void Load_NullSwitchesTheBlockOffAndRestoresDefaults()
    {
        TranscodeDraft draft = new()
        {
            Enabled = true, VideoCodec = CodecType.VP9, VideoWidth = 640, AudioSampleRate = 22_050
        };

        draft.Load(null);

        draft.Enabled.Should().BeFalse();
        draft.VideoEnabled.Should().BeFalse();
        draft.AudioEnabled.Should().BeFalse();
        draft.VideoCodec.Should().Be(TranscodeDraft.DefaultVideoCodec);
        draft.AudioCodec.Should().Be(TranscodeDraft.DefaultAudioCodec);
        draft.VideoWidth.Should().BeNull();
        draft.AudioSampleRate.Should().Be(TranscodeDraft.DefaultSampleRate);
        draft.AudioChannels.Should().Be(TranscodeDraft.DefaultChannels);
    }

    [Fact]
    public void Load_LeavesUnsetSizesAloneRatherThanZeroingThem()
    {
        TranscodeDraft draft = new();

        draft.Load(new TranscodingConfig
        {
            Video = new VideoTranscodeConfig { Codec = CodecType.H264 }
        });

        // «Не задано» и «ноль» - разные вещи: ноль означал бы рамку размером в ноль.
        draft.Enabled.Should().BeTrue();
        draft.VideoWidth.Should().BeNull();
        draft.VideoHeight.Should().BeNull();
        draft.VideoBitrateKbps.Should().BeNull();
    }

    [Fact]
    public void Validate_UnderstandsSourceProportionAndScale()
    {
        // Источник, пропорция и доля источника спорить не о чем: сервер поймёт всегда.
        TranscodeDraft source = new() { Enabled = true, VideoEnabled = true };
        source.Validate().Should().BeNull();

        TranscodeDraft scaled = new()
        {
            Enabled = true, VideoEnabled = true,
            VideoWidth = TranscodeCatalog.ToScale(50), VideoHeight = TranscodeDraft.Ratio
        };
        scaled.Validate().Should().BeNull();
    }

    [Fact]
    public void Validate_RejectsImpossibleScalesButNotOddPixels()
    {
        // Доля вне границ - опечатка, а не намерение.
        TranscodeDraft tiny = new() { Enabled = true, VideoEnabled = true, VideoWidth = 0.001 };
        tiny.Validate().Should().StartWith("Ширина - доля от источника только");

        // Нечётные пиксели сервер ровняет сам, поэтому шагу они не запрещены.
        TranscodeDraft odd = new()
        {
            Enabled = true, VideoEnabled = true, VideoWidth = 1281, VideoHeight = 720
        };
        odd.Validate().Should().BeNull();

        TranscodeDraft huge = new() { Enabled = true, VideoEnabled = true, VideoWidth = 9000 };
        huge.Validate().Should().StartWith("Ширина - не больше");
    }

    [Fact]
    public void Validate_RejectsImpossibleBitrates()
    {
        TranscodeDraft negative = new() { Enabled = true, VideoEnabled = true, VideoBitrateKbps = -1 };
        negative.Validate().Should().Be("Битрейт не может быть отрицательным.");

        TranscodeDraft huge = new() { Enabled = true, AudioEnabled = true, AudioBitrateKbps = 100_001 };
        huge.Validate().Should().StartWith("Битрейт не может превышать");
    }

    [Fact]
    public void Validate_RejectsChannelCountsTheServerWouldCoerce()
    {
        // EncoderFactory сводит каналы к моно или стерео молча: 5.1 станет моно без единого слова.
        TranscodeDraft five = new()
        {
            Enabled = true, AudioEnabled = true, AudioCodec = CodecType.AAC, AudioSampleRate = 48_000,
            AudioChannels = 6
        };

        five.Validate().Should().Be("Число каналов - от 1 до 2.");

        TranscodeDraft none = new()
        {
            Enabled = true, AudioEnabled = true, AudioCodec = CodecType.AAC, AudioSampleRate = 48_000,
            AudioChannels = 0
        };

        none.Validate().Should().Be("Число каналов - от 1 до 2.");
    }

    [Fact]
    public void Validate_RejectsSampleRatesTheCodecWillNotOpen()
    {
        // Неоткрытый энкодер - это passthrough, а не ошибка: канал тихо отдаст исходный кодек.
        TranscodeDraft opusAt44 = new()
        {
            Enabled = true, AudioEnabled = true, AudioCodec = CodecType.OPUS, AudioSampleRate = 44_100
        };

        opusAt44.Validate().Should().Contain("не частота для").And.Contain("8000, 12000, 16000, 24000, 48000");

        TranscodeDraft aacAt44 = new()
        {
            Enabled = true, AudioEnabled = true, AudioCodec = CodecType.AAC, AudioSampleRate = 44_100
        };

        aacAt44.Validate().Should().BeNull();
    }

    [Fact]
    public void Validate_CatchesCodecTheServerNeverDelivers()
    {
        // Такой конфиг приходит от старых клиентов и напрямую с сервера: транскодер его поднимет,
        // а отдавать будет исходный кодек - без ошибки пользователь этого не заметит.
        TranscodeDraft av1 = new() { Enabled = true, VideoEnabled = true, VideoCodec = CodecType.AV1 };

        av1.Validate().Should().StartWith("Видео AV1 сервер не отдаёт")
            .And.Contain("H.264, H.265 / HEVC, VP8, VP9");

        TranscodeDraft flac = new()
        {
            Enabled = true, AudioEnabled = true, AudioCodec = CodecType.FLAC, AudioSampleRate = 48_000
        };

        flac.Validate().Should().StartWith("Аудио FLAC сервер не отдаёт")
            .And.Contain("AAC, MP3, MP2, Opus");
    }

    [Fact]
    public void Validate_IgnoresTracksThatAreTurnedOff()
    {
        TranscodeDraft draft = new()
        {
            Enabled = true, VideoEnabled = true, AudioEnabled = false,
            AudioCodec = CodecType.OPUS, AudioSampleRate = 44_100, AudioChannels = 9
        };

        // Выключенная дорожка не участвует в проверке: её нет в конфиге.
        draft.Validate().Should().BeNull();
    }

    [Fact]
    public void Choices_OfferOnlyCodecsTheServerDelivers()
    {
        // Список выбора - единственная защита от молчаливого passthrough: сервер примет что угодно.
        // Таблицы переехали в контракт: по ним же сверяет себя v2-валидация на сервере.
        TranscodeCatalog.VideoCodecs.Should().Equal(CodecType.H264, CodecType.HEVC, CodecType.VP8, CodecType.VP9);
        TranscodeCatalog.AudioCodecs.Should().Equal(CodecType.AAC, CodecType.MP3, CodecType.MP2, CodecType.OPUS);

        TranscodeDraft.VideoCodecChoices.Select(c => c.Value).Should().Equal(TranscodeCatalog.VideoCodecs);
        TranscodeDraft.AudioCodecChoices.Select(c => c.Value).Should().Equal(TranscodeCatalog.AudioCodecs);
    }

    [Fact]
    public void SampleRatesFor_CoversEverySelectableCodec()
    {
        // Пустой список означал бы, что шаг никогда не пропустит этот кодек.
        foreach (CodecType codec in TranscodeCatalog.AudioCodecs)
        {
            TranscodeCatalog.SampleRatesFor(codec).Should().NotBeEmpty(codec.ToString());
        }

        TranscodeCatalog.SampleRatesFor(CodecType.AAC).Should().Contain(48_000);
        TranscodeCatalog.SampleRatesFor(CodecType.OPUS).Should().NotContain(44_100);
    }

    [Fact]
    public void Build_CarriesSidesVerbatim()
    {
        // Одна пара чисел и есть контракт: режим, проценты и флаги черновика на провод не едут.
        TranscodeDraft draft = new()
        {
            Enabled = true, VideoEnabled = true, RelativeMode = true,
            VideoWidth = TranscodeCatalog.ToScale(50), VideoHeight = TranscodeDraft.Ratio
        };

        VideoTranscodeConfig? video = draft.Build()!.Video;
        video!.Width.Should().Be(0.5);
        video.Height.Should().Be(-1);
    }

    [Fact]
    public void Load_ReadsTheScaleModeBackOutOfTheSides()
    {
        TranscodeDraft draft = new();

        draft.Load(new TranscodingConfig
        {
            Video = new VideoTranscodeConfig { Codec = CodecType.H264, Width = TranscodeCatalog.ToScale(75) }
        });

        draft.RelativeMode.Should().BeTrue();

        // Пиксели ни о каком масштабе не докладывают: режим остаётся фиксированным.
        draft.Load(new TranscodingConfig
        {
            Video = new VideoTranscodeConfig { Codec = CodecType.H264, Width = 1280, Height = 720 }
        });

        draft.RelativeMode.Should().BeFalse();
    }

    [Fact]
    public void ControlOf_ReadsTheThreeNumbersAsOneMode()
    {
        TranscodeCatalog.ControlOf(null, null, null).Should().Be(RateControl.Automatic);
        TranscodeCatalog.ControlOf(2000, null, null).Should().Be(RateControl.Average);

        // Потолок не выше среднего - не спор полей, а постоянный поток: сервер ровняет его сам.
        TranscodeCatalog.ControlOf(2000, 2000, null).Should().Be(RateControl.Constant);
        TranscodeCatalog.ControlOf(2000, 1500, null).Should().Be(RateControl.Constant);
        TranscodeCatalog.ControlOf(2000, 4000, null).Should().Be(RateControl.Capped);
        TranscodeCatalog.ControlOf(2000, null, 55).Should().Be(RateControl.Quality);
    }

    [Fact]
    public void UseControl_SendsOnlyWhatTheModeChose()
    {
        TranscodeDraft draft = new() { Enabled = true, VideoEnabled = true, VideoBitrateKbps = 2000 };

        draft.UseControl(RateControl.Quality);
        draft.RateMode.Should().Be(RateControl.Quality);
        draft.VideoBitrateKbps.Should().Be(2000);
        draft.VideoQuality.Should().Be(TranscodeDraft.NeutralQuality);

        // Под качеством битрейт скрыт, но не потерян - и на сервер он не уходит.
        draft.Build()!.Video!.Bitrate.Should().BeNull();
        draft.Build()!.Video!.Quality.Should().Be(TranscodeDraft.NeutralQuality);

        draft.UseControl(RateControl.Constant);
        draft.Build()!.Video!.MaxBitrate.Should().Be(2_000_000);
        draft.VideoQuality.Should().BeNull();

        draft.UseControl(RateControl.Automatic);
        draft.Build()!.Video!.Bitrate.Should().BeNull();
        draft.Build()!.Video!.Quality.Should().BeNull();
    }

    [Fact]
    public void Build_Load_RoundTripsTheCeilingAndQuality()
    {
        TranscodeDraft draft = new() { Enabled = true, VideoEnabled = true, VideoBitrateKbps = 2000 };

        draft.UseControl(RateControl.Capped);

        // Ходовой запас 1.5x - чтобы выбор переменного потока сразу становился настройкой.
        draft.VideoMaxBitrateKbps.Should().Be(3000);

        TranscodingConfig? config = draft.Build();
        config!.Video!.MaxBitrate.Should().Be(3_000_000);

        TranscodeDraft restored = new();
        restored.Load(config);

        restored.RateMode.Should().Be(RateControl.Capped);
        restored.VideoBitrateKbps.Should().Be(2000);
        restored.VideoMaxBitrateKbps.Should().Be(3000);
    }

    [Fact]
    public void Validate_RejectsModesMissingTheirNumbers()
    {
        TranscodeDraft constant = new() { Enabled = true, VideoEnabled = true, RateMode = RateControl.Constant };
        constant.Validate().Should().Be("Укажите битрейт - или выберите режим «Решает кодировщик».");

        TranscodeDraft lowCeiling = new()
        {
            Enabled = true, VideoEnabled = true, RateMode = RateControl.Capped,
            VideoBitrateKbps = 2000, VideoMaxBitrateKbps = 1500
        };
        lowCeiling.Validate().Should().Be("Потолок битрейта - число больше среднего.");

        TranscodeDraft quality = new()
        {
            Enabled = true, VideoEnabled = true, RateMode = RateControl.Quality, VideoQuality = 101
        };
        quality.Validate().Should().Be("Качество - число от 0 до 100.");
    }

    [Fact]
    public void Transcode_BelongsToTheFileSourceOnly()
    {
        // Состав шагов мастера строится по этому признаку: у генератора шага перекодирования нет.
        new FileSourceDraft().Transcode.Should().NotBeNull();
        ((ISourceDraft)new GeneratorDraft()).Transcode.Should().BeNull();
    }
}
