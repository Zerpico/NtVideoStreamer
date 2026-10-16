using System.Drawing;
using FluentAssertions;
using NtStreamer.Client.Core.Models.Channels;
using NtStreamer.SDK.Models;

namespace FrontendShared.Tests;

/// <summary>
/// Черновик перекодирования: намерение человека туда-обратно через контракт, перевод под версию
/// сервера в <see cref="TranscodeDraft.Build"/> и правила, которые сервер не проверяет сам.
/// </summary>
/// <remarks>
/// Сервер не отклоняет ни одну из этих ошибок: <c>TranscoderFactory</c> ловит любое исключение
/// создания транскодера и отдаёт дорожку как есть, поэтому проверка здесь - единственное место,
/// где пользователь узнаёт, что его настройка не применится.
/// </remarks>
public class TranscodeDraftTests
{
    private static readonly ServerTranscodeSupport NewServer = ServerTranscodeSupport.Full;
    private static readonly ServerTranscodeSupport OldServer = new(RelativeSize: false, RateControl: false);

    [Fact]
    public void Build_ReturnsNull_WhileTheBlockIsOff()
    {
        TranscodeDraft draft = new() { Enabled = false, SizeMode = SizeMode.Fixed, FixedWidth = 1280 };

        // Выключенный блок - это «файл идёт как есть», а не «перекодируй в пустые значения».
        draft.Build(NewServer).Should().BeNull();
        draft.Validate().Should().BeNull();
    }

    [Fact]
    public void Build_ReturnsNull_WhenEnabledButNoTrackWasChosen()
    {
        TranscodeDraft draft = new() { Enabled = true, VideoEnabled = false, AudioEnabled = false };

        draft.HasTargets.Should().BeFalse();
        draft.Build(NewServer).Should().BeNull();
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
            VideoCodec = CodecType.VP9, SizeMode = SizeMode.Fixed, FixedWidth = 640, FixedHeight = 360
        };

        TranscodingConfig? video = onlyVideo.Build(NewServer);
        video!.Video.Should().NotBeNull();
        video.Audio.Should().BeNull();

        TranscodeDraft onlyAudio = new()
        {
            Enabled = true, VideoEnabled = false, AudioEnabled = true, AudioCodec = CodecType.OPUS
        };

        TranscodingConfig? audio = onlyAudio.Build(NewServer);
        audio!.Video.Should().BeNull();
        audio.Audio.Should().NotBeNull();
    }

    [Fact]
    public void Build_Load_RoundTripsTheIntent()
    {
        TranscodeDraft draft = new()
        {
            Enabled = true,
            VideoEnabled = true,
            VideoCodec = CodecType.HEVC,
            SizeMode = SizeMode.Fixed,
            FixedWidth = 1280,
            FixedHeight = 720,
            BitrateMode = BitrateMode.Constant,
            VideoBitrateKbps = 2500,
            AudioEnabled = true,
            AudioCodec = CodecType.MP3,
            AudioSampleRate = 44_100,
            AudioChannels = 1,
            AudioBitrateKbps = 128
        };

        TranscodingConfig? config = draft.Build(NewServer);
        TranscodeDraft restored = new();
        restored.Load(config);

        restored.SizeMode.Should().Be(SizeMode.Fixed);
        restored.FixedWidth.Should().Be(1280);
        restored.FixedHeight.Should().Be(720);
        restored.BitrateMode.Should().Be(BitrateMode.Constant);
        restored.VideoBitrateKbps.Should().Be(2500);
        restored.AudioCodec.Should().Be(CodecType.MP3);
        restored.AudioSampleRate.Should().Be(44_100);
        restored.AudioChannels.Should().Be(1);
        restored.AudioBitrateKbps.Should().Be(128);
    }

    [Fact]
    public void Build_ConvertsKbpsToBitsPerSecond()
    {
        TranscodeDraft draft = new()
        {
            Enabled = true, VideoEnabled = true, AudioEnabled = true,
            BitrateMode = BitrateMode.Constant, VideoBitrateKbps = 2500, AudioBitrateKbps = 128
        };

        TranscodingConfig? config = draft.Build(NewServer);

        // Пользователь думает в кбит/с, контракт говорит в бит/с: пересчёт живёт только здесь.
        config!.Video!.Bitrate.Should().Be(2_500_000);
        config.Audio!.Bitrate.Should().Be(128_000);
    }

    [Fact]
    public void Load_NullSwitchesTheBlockOffAndRestoresDefaults()
    {
        TranscodeDraft draft = new()
        {
            Enabled = true, VideoCodec = CodecType.VP9, SizeMode = SizeMode.Fixed, FixedWidth = 640,
            AudioSampleRate = 22_050
        };

        draft.Load(null);

        draft.Enabled.Should().BeFalse();
        draft.VideoEnabled.Should().BeFalse();
        draft.AudioEnabled.Should().BeFalse();
        draft.VideoCodec.Should().Be(TranscodeDraft.DefaultVideoCodec);
        draft.AudioCodec.Should().Be(TranscodeDraft.DefaultAudioCodec);
        draft.SizeMode.Should().Be(SizeMode.Scale);
        draft.ScalePercent.Should().Be(TranscodeDraft.DefaultPercent);
        draft.AudioSampleRate.Should().Be(TranscodeDraft.DefaultSampleRate);
        draft.AudioChannels.Should().Be(TranscodeDraft.DefaultChannels);
    }

    [Fact]
    public void Load_ReadsScaleBackAsAPercent()
    {
        TranscodeDraft draft = new();

        draft.Load(new TranscodingConfig
        {
            Video = new VideoTranscodeConfig { Codec = CodecType.H264, Width = 0.75, Height = 0.75 }
        });

        draft.Enabled.Should().BeTrue();
        draft.SizeMode.Should().Be(SizeMode.Scale);
        draft.ScalePercent.Should().Be(75);

        // Пиксели - фиксированный размер, масштаб возвращается к 100%.
        draft.Load(new TranscodingConfig
        {
            Video = new VideoTranscodeConfig { Codec = CodecType.H264, Width = 1280, Height = 720 }
        });

        draft.SizeMode.Should().Be(SizeMode.Fixed);
        draft.FixedWidth.Should().Be(1280);
        draft.FixedHeight.Should().Be(720);
    }

    [Fact]
    public void Load_LeavesUnsetSizeAsScaleAtSource()
    {
        TranscodeDraft draft = new();

        draft.Load(new TranscodingConfig
        {
            Video = new VideoTranscodeConfig { Codec = CodecType.H264 }
        });

        // Ничего не задано - масштаб 100%, то есть как в источнике.
        draft.Enabled.Should().BeTrue();
        draft.SizeMode.Should().Be(SizeMode.Scale);
        draft.ScalePercent.Should().Be(TranscodeDraft.DefaultPercent);
        draft.BitrateMode.Should().Be(BitrateMode.Auto);
    }

    [Fact]
    public void NewServer_CarriesScaleAsFractions()
    {
        // 100% - это «как в источнике», уходит нулями; прочее - дробью.
        TranscodeDraft full = new()
        {
            Enabled = true, VideoEnabled = true, SizeMode = SizeMode.Scale, ScalePercent = 100
        };
        VideoTranscodeConfig? video = full.Build(NewServer)!.Video;
        video!.Width.Should().Be(0);
        video.Height.Should().Be(0);

        TranscodeDraft half = new()
        {
            Enabled = true, VideoEnabled = true, SizeMode = SizeMode.Scale, ScalePercent = 50
        };
        VideoTranscodeConfig? halved = half.Build(NewServer)!.Video;
        halved!.Width.Should().Be(0.5);
        halved.Height.Should().Be(0.5);
    }

    [Fact]
    public void Scale_AboveSource_GoesAsExactPixels_SinceAFractionOverOneMeansPixels()
    {
        // 150% дробью не выразить: 1.5 на проводе - это 1.5 пикселя (кадр 2×2). Увеличение считается
        // в точные пиксели по размеру источника - и новому серверу, и старому.
        TranscodeDraft draft = new()
        {
            Enabled = true, VideoEnabled = true, SizeMode = SizeMode.Scale, ScalePercent = 150
        };

        VideoTranscodeConfig? modern = draft.Build(NewServer, sourceWidth: 1280, sourceHeight: 720)!.Video;
        modern!.Width.Should().Be(1920);
        modern.Height.Should().Be(1080);

        VideoTranscodeConfig? legacy = draft.Build(OldServer, 1280, 720)!.Video;
        legacy!.Width.Should().Be(1920);
        legacy.Height.Should().Be(1080);

        // Без размера источника увеличить вслепую нечего - остаётся источник.
        VideoTranscodeConfig? blind = draft.Build(NewServer)!.Video;
        blind!.Width.Should().Be(0);
        blind.Height.Should().Be(0);
    }

    [Fact]
    public void ResolveTarget_PreviewsUpscaleToExactPixels()
    {
        // Предпросмотр на интерфейсе считает то же, что уйдёт на сервер: 150% от 1280×720 - это 1920×1080,
        // а не 2×2 (дробь 1.5, прочитанная как пиксели).
        TranscodeDraft up = new() { SizeMode = SizeMode.Scale, ScalePercent = 150 };
        up.ResolveTarget(new Size(1280, 720)).Should().Be(new Size(1920, 1080));

        TranscodeDraft down = new() { SizeMode = SizeMode.Scale, ScalePercent = 50 };
        down.ResolveTarget(new Size(1280, 720)).Should().Be(new Size(640, 360));

        TranscodeDraft same = new() { SizeMode = SizeMode.Scale, ScalePercent = 100 };
        same.ResolveTarget(new Size(1280, 720)).Should().Be(new Size(1280, 720));
    }

    [Fact]
    public void NewServer_CarriesAutoSideAsProportion()
    {
        // Пустая сторона фиксированного размера - по пропорции второй (-1 в контракте).
        TranscodeDraft draft = new()
        {
            Enabled = true, VideoEnabled = true, SizeMode = SizeMode.Fixed, FixedWidth = 1280, FixedHeight = null
        };

        VideoTranscodeConfig? video = draft.Build(NewServer)!.Video;
        video!.Width.Should().Be(1280);
        video.Height.Should().Be(-1);
    }

    [Fact]
    public void OldServer_ComputesExactPixelsFromTheSourceSize()
    {
        // Старый сервер дроби не разберёт: масштаб 50% от 1920×1080 считается в пиксели на клиенте.
        TranscodeDraft scaled = new()
        {
            Enabled = true, VideoEnabled = true, SizeMode = SizeMode.Scale, ScalePercent = 50
        };
        VideoTranscodeConfig? video = scaled.Build(OldServer, sourceWidth: 1920, sourceHeight: 1080)!.Video;
        video!.Width.Should().Be(960);
        video.Height.Should().Be(540);

        // Автоматическая сторона тоже считается в пиксели по пропорции.
        TranscodeDraft fixedWidth = new()
        {
            Enabled = true, VideoEnabled = true, SizeMode = SizeMode.Fixed, FixedWidth = 1280, FixedHeight = null
        };
        VideoTranscodeConfig? byRatio = fixedWidth.Build(OldServer, 1920, 1080)!.Video;
        byRatio!.Width.Should().Be(1280);
        byRatio.Height.Should().Be(720);
    }

    [Fact]
    public void OldServer_WithoutSourceSize_KeepsOnlyPixels()
    {
        // Размер источника неизвестен: доли считать не из чего, уходят нулями (как в источнике).
        TranscodeDraft scaled = new()
        {
            Enabled = true, VideoEnabled = true, SizeMode = SizeMode.Scale, ScalePercent = 50
        };
        VideoTranscodeConfig? video = scaled.Build(OldServer)!.Video;
        video!.Width.Should().Be(0);
        video.Height.Should().Be(0);

        // Явные пиксели уходят как есть.
        TranscodeDraft pixels = new()
        {
            Enabled = true, VideoEnabled = true, SizeMode = SizeMode.Fixed, FixedWidth = 1280, FixedHeight = 720
        };
        VideoTranscodeConfig? exact = pixels.Build(OldServer)!.Video;
        exact!.Width.Should().Be(1280);
        exact.Height.Should().Be(720);
    }

    [Fact]
    public void ConstantBitrate_PinsTheCeilingToTheAverageOnlyOnTheNewServer()
    {
        TranscodeDraft draft = new()
        {
            Enabled = true, VideoEnabled = true, BitrateMode = BitrateMode.Constant, VideoBitrateKbps = 2000
        };

        // Новый сервер понимает потолок: постоянный поток - это потолок, равный среднему.
        VideoTranscodeConfig? modern = draft.Build(NewServer)!.Video;
        modern!.Bitrate.Should().Be(2_000_000);
        modern.MaxBitrate.Should().Be(2_000_000);
        modern.Quality.Should().BeNull();

        // Старый потолок не понимает: уходит только средний битрейт.
        VideoTranscodeConfig? legacy = draft.Build(OldServer)!.Video;
        legacy!.Bitrate.Should().Be(2_000_000);
        legacy.MaxBitrate.Should().BeNull();
    }

    [Fact]
    public void VariableBitrate_SendsQualityOnlyWhenTheServerUnderstandsIt()
    {
        TranscodeDraft draft = new()
        {
            Enabled = true, VideoEnabled = true, BitrateMode = BitrateMode.Variable, VideoQuality = 70
        };

        // Новый сервер понимает качество.
        VideoTranscodeConfig? modern = draft.Build(NewServer)!.Video;
        modern!.Quality.Should().Be(70);
        modern.Bitrate.Should().BeNull();
        modern.MaxBitrate.Should().BeNull();

        // Старый качество не умеет: отдаём решение кодировщику, ничего не задавая.
        VideoTranscodeConfig? legacy = draft.Build(OldServer)!.Video;
        legacy!.Quality.Should().BeNull();
        legacy.Bitrate.Should().BeNull();
        legacy.MaxBitrate.Should().BeNull();
    }

    [Fact]
    public void AutoBitrate_SendsNothing()
    {
        TranscodeDraft draft = new()
        {
            Enabled = true, VideoEnabled = true, BitrateMode = BitrateMode.Auto,
            VideoBitrateKbps = 3000, VideoQuality = 40
        };

        // «Решает кодировщик»: ни битрейт, ни качество не уходят, даже если поля помнят ввод.
        VideoTranscodeConfig? video = draft.Build(NewServer)!.Video;
        video!.Bitrate.Should().BeNull();
        video.MaxBitrate.Should().BeNull();
        video.Quality.Should().BeNull();
    }

    [Fact]
    public void Validate_UnderstandsScaleAndAutoSides()
    {
        // Масштаб в границах и автоматические стороны спорить не о чем: сервер поймёт всегда.
        TranscodeDraft scaled = new()
        {
            Enabled = true, VideoEnabled = true, SizeMode = SizeMode.Scale, ScalePercent = 50
        };
        scaled.Validate().Should().BeNull();

        TranscodeDraft auto = new()
        {
            Enabled = true, VideoEnabled = true, SizeMode = SizeMode.Fixed, FixedWidth = null, FixedHeight = null
        };
        auto.Validate().Should().BeNull();
    }

    [Fact]
    public void Validate_RejectsImpossibleScalesButNotOddPixels()
    {
        TranscodeDraft tiny = new()
        {
            Enabled = true, VideoEnabled = true, SizeMode = SizeMode.Scale, ScalePercent = 0
        };
        tiny.Validate().Should().StartWith("Масштаб -");

        // Нечётные пиксели сервер ровняет сам, поэтому шагу они не запрещены.
        TranscodeDraft odd = new()
        {
            Enabled = true, VideoEnabled = true, SizeMode = SizeMode.Fixed, FixedWidth = 1281, FixedHeight = 720
        };
        odd.Validate().Should().BeNull();

        TranscodeDraft huge = new()
        {
            Enabled = true, VideoEnabled = true, SizeMode = SizeMode.Fixed, FixedWidth = 9000
        };
        huge.Validate().Should().StartWith("Ширина - не больше");
    }

    [Fact]
    public void Validate_RejectsImpossibleBitrates()
    {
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
    public void Validate_RejectsConstantBitrateWithoutANumber()
    {
        TranscodeDraft draft = new()
        {
            Enabled = true, VideoEnabled = true, BitrateMode = BitrateMode.Constant, VideoBitrateKbps = null
        };

        draft.Validate().Should().Be("Укажите битрейт - или выберите «Качество» либо «Решает кодировщик».");
    }

    [Fact]
    public void Validate_RejectsQualityOutOfRange()
    {
        TranscodeDraft draft = new()
        {
            Enabled = true, VideoEnabled = true, BitrateMode = BitrateMode.Variable, VideoQuality = 101
        };

        draft.Validate().Should().Be("Качество - число от 0 до 100.");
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
    public void Transcode_BelongsToTheFileSourceOnly()
    {
        // Состав шагов мастера строится по этому признаку: у генератора шага перекодирования нет.
        new FileSourceDraft().Transcode.Should().NotBeNull();
        ((ISourceDraft)new GeneratorDraft()).Transcode.Should().BeNull();
    }

    [Theory]
    [InlineData(null, null, null, RateControl.Automatic)]
    [InlineData(2000, null, null, RateControl.Average)]
    [InlineData(2000, 2000, null, RateControl.Constant)]
    [InlineData(2000, 3000, null, RateControl.Capped)]
    [InlineData(null, null, 70, RateControl.Quality)]
    [InlineData(null, 3000, null, RateControl.Automatic)]
    public void ControlOf_ReadsRateFieldsTheWayTheEncoderDoes(int? bitrate, int? maxBitrate, int? quality,
        RateControl expected)
    {
        // Единый разбор для сводки и валидатора. Последний случай - потолок без среднего: кодировщик
        // его игнорирует (гейт average > 0), поэтому и читается он как «решает кодировщик», не Capped.
        TranscodeCatalog.ControlOf(bitrate, maxBitrate, quality).Should().Be(expected);
    }
}
