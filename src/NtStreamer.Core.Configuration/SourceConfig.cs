using System.Text.Json.Serialization;
using NtStreamer.Core.Models;

namespace NtStreamer.Core.Configuration;

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(FileSourceConfig), typeDiscriminator: "file")]
[JsonDerivedType(typeof(GeneratorSourceConfig), typeDiscriminator: "generator")]
public abstract class SourceConfig
{
    public required string Path { get; set; }
    public bool Enabled { get; set; } = true;

    public static string NormalizePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return string.Empty;
        return path.Trim().Trim('/').Trim('\\');
    }

    public abstract SourceConfig Clone();
}

public class FileSourceConfig : SourceConfig
{
    /// <summary>
    /// Путь к файлу на диске сервера. В HTTP-контракте (<c>NtStreamer.SDK.Models.FileSourceConfig</c>)
    /// такого поля нет: файл задаётся ссылкой на медиахранилище (<see cref="StorageFileId"/>).
    /// Остаётся только для чтения конфигов, заведённых прежним способом, - <c>server_config.json</c>
    /// с путём продолжает запускаться, а правка такого канала через API переводит его на хранилище.
    /// </summary>
    [Obsolete("Файл задаётся StorageFileId. Этот путь - только легаси-конфиги прежнего способа, через API он не приходит.")]
    public string FilePath { get; set; } = string.Empty;

    /// <summary>Файл из медиахранилища; null - легаси-конфиг с прямым путём.</summary>
    public Guid? StorageFileId { get; set; }

    /// <summary> Параметры транскодинга. Если null - стримим файл как есть (только demux) </summary>
    public TranscodingConfig? Transcoding { get; set; }

    public FileSourceConfig()
    {
    }

    public override SourceConfig Clone() => new FileSourceConfig
    {
        Path = Path,
        Enabled = Enabled,
#pragma warning disable CS0618 // Легаси-поле: копия конфига не должна его потерять, иначе канал с прямым путём перестанет запускаться.
        FilePath = FilePath,
#pragma warning restore CS0618
        StorageFileId = StorageFileId,
        Transcoding = Transcoding?.Clone()
    };
}

/// <summary>
/// Опции транскодинга. HW-ускорение выбирается автоматически (NVIDIA -> Intel -> software).
/// Нет блока Video/Audio - соответствующий трек идёт как есть.
/// </summary>
public class TranscodingConfig
{
    /// <summary> Видеотранскодинг. null - оставить видео как есть </summary>
    public VideoTranscodeConfig? Video { get; set; }

    /// <summary> Аудиотранскодинг. null - оставить аудио как есть </summary>
    public AudioTranscodeConfig? Audio { get; set; }

    /// <summary> Фильтры между декодером и энкодером, по порядку </summary>
    public List<FilterConfig>? Filters { get; set; } = [];

    public TranscodingConfig Clone() => new()
    {
        Video = Video?.Clone(),
        Audio = Audio?.Clone(),
        Filters = Filters == null ? null : [.. Filters.Select(f => f.Clone())]
    };
}

/// <summary>Параметры транскодинга видео</summary>
public class VideoTranscodeConfig
{
    /// <summary> Целевой кодек: H264, HEVC, VVC, VP8, VP9, MPEG2VIDEO, MPEG4 </summary>
    public CodecType Codec { get; set; } = CodecType.H264;

    /// <summary> Ширина. null - как в источнике </summary>
    public int? Width { get; set; }

    /// <summary> Высота. null - как в источнике </summary>
    public int? Height { get; set; }

    /// <summary> Целевой битрейт, бит/с </summary>
    public int? Bitrate { get; set; }

    public VideoTranscodeConfig Clone() => new()
    {
        Codec = Codec,
        Width = Width,
        Height = Height,
        Bitrate = Bitrate
    };
}

/// <summary>Параметры транскодинга аудио.</summary>
public class AudioTranscodeConfig
{
    /// <summary> Целевой кодек: AAC, MP3, MP2, OPUS, PCM_ALAW, PCM_MULAW, ADPCM_G722, ADPCM_G726 и др </summary>
    public CodecType Codec { get; set; } = CodecType.AAC;

    /// <summary> Частота дискретизации </summary>
    public int SampleRate { get; set; } = 48000;

    /// <summary> Число каналов </summary>
    public int Channels { get; set; } = 2;

    /// <summary> Целевой битрейт, бит/с </summary>
    public int? Bitrate { get; set; }

    public AudioTranscodeConfig Clone() => new()
    {
        Codec = Codec,
        SampleRate = SampleRate,
        Channels = Channels,
        Bitrate = Bitrate
    };
}

/// <summary>Базовый класс фильтра между декодером и энкодером.</summary>
//[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
public class FilterConfig
{
    public FilterConfig Clone() => new();
}

public class GeneratorSourceConfig : SourceConfig
{
    public int Width { get; set; } = 640;
    public int Height { get; set; } = 480;
    public int Fps { get; set; } = 25;
    public FrameGeneratorType Pattern { get; set; } = FrameGeneratorType.Box;

    public CodecType? VideoCodec { get; set; }

    public GeneratorSourceConfig()
    {
    }

    public override SourceConfig Clone() => new GeneratorSourceConfig
    {
        Path = Path,
        Enabled = Enabled,
        Width = Width,
        Height = Height,
        Fps = Fps,
        Pattern = Pattern,
        VideoCodec = VideoCodec
    };
}

/// <summary>Тип тестового паттерна источника</summary>
public enum FrameGeneratorType
{
    Box = 0,
    TvTest = 1,
    MovingBall = 2,
    ScrollingBars = 3,
    Checkerboard = 4
}
