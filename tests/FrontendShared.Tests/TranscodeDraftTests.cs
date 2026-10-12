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
            VideoBitrateKbps = 2500, AudioBitrateKbps = 128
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
    public void Validate_RequiresWidthAndHeightAsAPair()
    {
        TranscodeDraft half = new() { Enabled = true, VideoEnabled = true, VideoWidth = 1280 };
        half.Validate().Should().Be(
            "Укажите ширину и высоту вместе или оставьте оба поля пустыми.");

        TranscodeDraft both = new() { Enabled = true, VideoEnabled = true, VideoWidth = 1280, VideoHeight = 720 };
        both.Validate().Should().BeNull();

        TranscodeDraft neither = new() { Enabled = true, VideoEnabled = true };
        neither.Validate().Should().BeNull();
    }

    [Fact]
    public void Validate_RejectsOddSizesTheEncoderWillNotOpen()
    {
        // Нечётная сторона - не предупреждение, а молчаливый passthrough: контекст 4:2:0
        // на ней не открывается, как и у генератора.
        TranscodeDraft odd = new()
        {
            Enabled = true, VideoEnabled = true, VideoWidth = 1281, VideoHeight = 720
        };

        odd.Validate().Should().Be("Ширина и высота должны быть чётными - кадр кодируется в 4:2:0.");

        // Пустая пара - не нечётная: нулевые значения здесь не появляются.
        TranscodeDraft unset = new() { Enabled = true, VideoEnabled = true };
        unset.Validate().Should().BeNull();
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
        TranscodeDraft.SupportedVideoCodecs.Should().Equal(
            CodecType.H264, CodecType.HEVC, CodecType.VP8, CodecType.VP9);
        TranscodeDraft.SupportedAudioCodecs.Should().Equal(
            CodecType.AAC, CodecType.MP3, CodecType.MP2, CodecType.OPUS);

        TranscodeDraft.VideoCodecChoices.Select(c => c.Value)
            .Should().Equal(TranscodeDraft.SupportedVideoCodecs);
        TranscodeDraft.AudioCodecChoices.Select(c => c.Value)
            .Should().Equal(TranscodeDraft.SupportedAudioCodecs);
    }

    [Fact]
    public void SampleRatesFor_CoversEverySelectableCodec()
    {
        // Пустой список означал бы, что шаг никогда не пропустит этот кодек.
        foreach (CodecType codec in TranscodeDraft.SupportedAudioCodecs)
        {
            TranscodeDraft.SampleRatesFor(codec).Should().NotBeEmpty(codec.ToString());
        }

        TranscodeDraft.SampleRatesFor(CodecType.AAC).Should().Contain(48_000);
        TranscodeDraft.SampleRatesFor(CodecType.OPUS).Should().NotContain(44_100);
    }

    [Fact]
    public void Transcode_BelongsToTheFileSourceOnly()
    {
        // Состав шагов мастера строится по этому признаку: у генератора шага перекодирования нет.
        new FileSourceDraft().Transcode.Should().NotBeNull();
        ((ISourceDraft)new GeneratorDraft()).Transcode.Should().BeNull();
    }
}
