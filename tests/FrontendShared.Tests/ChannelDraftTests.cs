using FluentAssertions;
using NtStreamer.Client.Core.Models.Channels;
using NtStreamer.Client.Core.Models.Storage;
using NtStreamer.SDK.Models;
using NtStreamer.SDK.Models.Responses;

namespace FrontendShared.Tests;

/// <summary>
/// Черновик канала: круг контракта туда-обратно, жизнь настроек ненабранных источников при смене
/// типа, нормализация пути и признак «пользователь что-то ввёл».
/// </summary>
/// <remarks>
/// Проверка идёт через <see cref="ChannelDraft.BuildSourceConfig"/> - тем же вызовом, каким мастер
/// собирает тело <c>POST</c>/<c>PUT</c>, поэтому расхождения между проверяемым здесь и уходящим на
/// сервер не бывает.
/// </remarks>
public class ChannelDraftTests
{
    [Fact]
    public void Seed_FileSource_RoundTripsConfigIncludingTranscoding()
    {
        UploadFileResponse file = Row();
        FileSourceConfig source = new()
        {
            Path = "demo",
            Enabled = false,
            StorageFileId = file.Id,
            Transcoding = new TranscodingConfig
            {
                Video = new VideoTranscodeConfig
                {
                    // Постоянный битрейт: в упрощённой модели CBR - это потолок, равный среднему.
                    Codec = CodecType.HEVC, Width = 1280, Height = 720,
                    Bitrate = 2_500_000, MaxBitrate = 2_500_000,
                },
                Audio = new AudioTranscodeConfig
                {
                    Codec = CodecType.OPUS, SampleRate = 44_100, Channels = 2, Bitrate = 128_000,
                },
            },
        };
        ChannelDraft draft = new();

        draft.Seed(source, file);

        // Перекодирование живёт на черновике файла: серверный битрейт в бит/с складывается в кбит/с.
        draft.FileSource.Transcode.VideoBitrateKbps.Should().Be(2500);
        draft.FileSource.Transcode.AudioBitrateKbps.Should().Be(128);
        draft.FileSource.File!.File.Should().BeSameAs(file);

        draft.BuildSourceConfig().Should().BeEquivalentTo(source);
    }

    [Fact]
    public void Seed_GeneratorSource_RoundTripsTheSameConfig()
    {
        GeneratorSourceConfig source = new()
        {
            Path = "gen", Enabled = true, Width = 1280, Height = 720, Fps = 50,
            Pattern = FrameGeneratorType.TvTest, VideoCodec = CodecType.VP9,
        };
        ChannelDraft draft = new();

        draft.Seed(source);

        draft.BuildSourceConfig().Should().BeEquivalentTo(source);
    }

    [Fact]
    public void Seed_UnknownSource_ThrowsInsteadOfHalfFilling()
    {
        ChannelDraft draft = new();

        // Половина черновика из незнакомого конфига - это канал, который уйдёт на сервер неполным.
        Action act = () => draft.Seed(new RtspSourceConfig { Path = "rtsp://cam" });

        act.Should().Throw<ArgumentException>().WithMessage("*RtspSourceConfig*");
        draft.Type.Should().Be(ChannelSourceType.None);
        draft.Source.Should().BeNull();
    }

    [Fact]
    public void Seed_FileDeletedFromStorage_KeepsTranscodingAndAsksForNewFile()
    {
        ChannelDraft draft = new();
        FileSourceConfig source = new()
        {
            Path = "demo",
            StorageFileId = Guid.NewGuid(),
            Transcoding = new TranscodingConfig
            {
                Video = new VideoTranscodeConfig { Width = 640, Height = 360 },
            },
        };

        // Снимок файла получить не удалось: конфига это не отменяет.
        draft.Seed(source, storageFile: null);

        draft.FileSource.File.Should().BeNull();
        draft.Source!.Validate().Should().Be("Выберите файл из медиахранилища.");

        // Настройки этого канала теряться не должны - выберут только файл, а не перекодирование заново.
        draft.FileSource.Transcode.SizeMode.Should().Be(SizeMode.Fixed);
        draft.FileSource.Transcode.FixedWidth.Should().Be(640);

        Action act = () => draft.BuildSourceConfig();
        act.Should().Throw<InvalidOperationException>().WithMessage("Файл источника не выбран.");
    }

    [Fact]
    public void Seed_ResetsTheSourcesThatTheConfigDoesNotDescribe()
    {
        ChannelDraft draft = new();
        draft.Generator.Width = 1024;
        draft.Generator.Pattern = FrameGeneratorType.TvTest;
        draft.FileSource.File = new StorageFileItem(Row());

        draft.Seed(new GeneratorSourceConfig { Path = "gen" });

        // В конфиге генератора файловых настроек нет: показать их после правки чужого канала нечем,
        // и шаг источника не должен выдать их за выбранные.
        draft.FileSource.File.Should().BeNull();
        draft.FileSource.Transcode.Enabled.Should().BeFalse();

        ChannelDraft other = new();
        other.Generator.Width = 1024;

        other.Seed(new FileSourceConfig { Path = "demo", StorageFileId = Guid.NewGuid() }, Row());

        // И в обратную сторону то же самое: генератор возвращается к серверным значениям по умолчанию.
        other.Generator.Width.Should().Be(640);
        other.Generator.Pattern.Should().Be(FrameGeneratorType.Box);
    }

    [Fact]
    public void SetType_KeepsEverySourcesSettingsUntilSubmit()
    {
        ChannelDraft draft = new();
        UploadFileResponse file = Row();
        draft.SetType(ChannelSourceType.File);
        draft.FileSource.File = new StorageFileItem(file);
        draft.SetType(ChannelSourceType.Generator);
        draft.Generator.Width = 1024;

        draft.SetType(ChannelSourceType.File);

        // Возврат на файл не теряет его выбор, а возврат на генератор - его размеров: черновики живут
        // рядом и обнуляются только правкой чужого конфига.
        draft.FileSource.File!.Id.Should().Be(file.Id);
        draft.Generator.Width.Should().Be(1024);

        // На сервер уходит только активный источник.
        draft.BuildSourceConfig().Should().BeAssignableTo<FileSourceConfig>();
        draft.SetType(ChannelSourceType.Generator);
        draft.BuildSourceConfig().Should().BeAssignableTo<GeneratorSourceConfig>()
            .Which.Width.Should().Be(1024);
    }

    [Fact]
    public void BuildSourceConfig_WithoutType_Throws()
    {
        ChannelDraft draft = new();

        Action act = () => draft.BuildSourceConfig();

        act.Should().Throw<InvalidOperationException>().WithMessage("Тип источника не выбран.");
        draft.Source.Should().BeNull();
    }

    [Fact]
    public void Source_ValidatesTheActiveDraft()
    {
        ChannelDraft draft = new();
        draft.SetType(ChannelSourceType.Generator);
        draft.Generator.Width = 641;

        // Правила самих настроек знает только черновик источника: отсюда они и приходят.
        draft.Source!.Validate().Should().Be(
            "Ширина и высота должны быть чётными - генератор кодирует кадр в 4:2:0.");
    }

    [Fact]
    public void IsDirty_KnowsAnUntouchedDraftFromAFilledOne()
    {
        ChannelDraft draft = new();
        draft.IsDirty.Should().BeFalse();

        draft.Path = "demo";
        draft.IsDirty.Should().BeTrue();

        draft.Path = "  ";
        draft.IsDirty.Should().BeFalse();

        draft.Path = null;
        draft.SetType(ChannelSourceType.Generator);
        draft.IsDirty.Should().BeTrue();
    }

    [Fact]
    public void IsDirty_EditingNeverAsksToLeave()
    {
        ChannelDraft draft = new();
        draft.BeginEdit("demo");

        draft.IsNew.Should().BeFalse();
        // До отправки на сервер в правке терять нечего: черновик равен тому, что уже лежит на сервере.
        draft.IsDirty.Should().BeFalse();

        draft.Path = "другое";
        draft.IsDirty.Should().BeFalse();
    }

    [Fact]
    public void Seed_NormalizesThePathAndKeepsItInOneShape()
    {
        ChannelDraft draft = new();

        draft.Seed(new GeneratorSourceConfig { Path = " /Demo Ball/ " });

        // Шаг имени показывает путь черновика, а PUT уходит по OriginalPath: расходиться им нечем.
        draft.OriginalPath.Should().Be("Demo Ball");
        draft.Path.Should().Be(draft.OriginalPath);
        draft.BuildSourceConfig().Path.Should().Be("Demo Ball");
    }

    [Fact]
    public void SuggestPath_TakesTheNameFromTheChosenFile()
    {
        ChannelDraft draft = new();
        draft.SetType(ChannelSourceType.File);
        draft.FileSource.File = new StorageFileItem(Row("My:Episode.mp4"));

        draft.SuggestPath().Should().BeTrue();
        draft.Path.Should().Be("My-Episode");

        // Своё имя пользователя перекрывать нечем.
        draft.Path = "mine";
        draft.SuggestPath().Should().BeFalse();
        draft.Path.Should().Be("mine");
    }

    [Fact]
    public void SuggestPath_HasNothingToOfferOutsideAFile()
    {
        ChannelDraft draft = new();
        draft.SetType(ChannelSourceType.Generator);

        draft.SuggestPath().Should().BeFalse();
        draft.Path.Should().BeNull();
    }

    [Fact]
    public void SuggestPath_LeavesAnEditingChannelAlone()
    {
        ChannelDraft draft = new();
        UploadFileResponse file = Row();
        draft.Seed(new FileSourceConfig { Path = "demo", StorageFileId = file.Id }, file);

        draft.SuggestPath().Should().BeFalse();
        draft.Path.Should().Be("demo");
    }

    // ---- помощники ---------------------------------------------------------

    private static UploadFileResponse Row(string filename = "file-01.mp4") => new()
    {
        Id = Guid.NewGuid(),
        Filename = filename,
        MimeType = "video/mp4",
        Length = 1024,
        UploadDate = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc),
    };

    /// <summary>Конфиг источника, которого в каталоге нет: черновика под него не существует.</summary>
    private sealed class RtspSourceConfig : SourceConfig;
}
