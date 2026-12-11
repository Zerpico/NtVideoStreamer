using System.Text.Json.Serialization;
using NtStreamer.Core.Models;
using NtStreamer.Core.Models.Devices;

namespace NtStreamer.Core.Configuration;

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(FileSourceConfig), typeDiscriminator: "file")]
[JsonDerivedType(typeof(GeneratorSourceConfig), typeDiscriminator: "generator")]
[JsonDerivedType(typeof(DeviceSourceConfig), typeDiscriminator: "device")]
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

    /// <summary> Целевая ширина: пусто или 0 - как в источнике, -1 - по пропорции второй стороны,
    /// 0..1 - доля источника, больше 1 - пиксели; разбор - <see cref="VideoSizeResolver"/> </summary>
    public double? Width { get; set; }

    /// <summary> Целевая высота; значения те же, что у <see cref="Width"/> </summary>
    public double? Height { get; set; }

    /// <summary> Целевой битрейт, бит/с - среднее за всю передачу </summary>
    public int? Bitrate { get; set; }

    /// <summary> Потолок битрейта, бит/с: равный <see cref="Bitrate"/> - поток постоянный, больший -
    /// переменный в пределах потолка; пусто - пики не ограничены </summary>
    public int? MaxBitrate { get; set; }

    /// <summary> Качество 0..100 (выше = лучше); задано - оба битрейта не читаются </summary>
    public int? Quality { get; set; }

    public VideoTranscodeConfig Clone() => new()
    {
        Codec = Codec,
        Width = Width,
        Height = Height,
        Bitrate = Bitrate,
        MaxBitrate = MaxBitrate,
        Quality = Quality
    };
}

/// <summary>Параметры транскодинга аудио.</summary>
public class AudioTranscodeConfig
{
    /// <summary> Целевой кодек: AAC, MP3, MP2, OPUS, PCM_ALAW, PCM_MULAW, ADPCM_G722, ADPCM_G726 и др </summary>
    public CodecType Codec { get; set; } = CodecType.AAC;

    /// <summary> Частота дискретизации </summary>
    public SampleRate SampleRate { get; set; } = SampleRate.Hz48000;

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

    public int? Bitrate { get; set; }
    public int? MaxBitrate { get; set; }
    public int? Quality { get; set; }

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
        VideoCodec = VideoCodec,
        Bitrate = Bitrate,
        MaxBitrate = MaxBitrate,
        Quality = Quality
    };
}

/// <summary>
/// Камера и, по желанию, микрофон. Сырые кадры стримятся только с <see cref="TranscodingConfig.Video"/>,
/// микрофон - только с <see cref="TranscodingConfig.Audio"/>.
/// </summary>
public class DeviceSourceConfig : SourceConfig
{
    public required string VideoDeviceId { get; set; }

    /// <summary> Режим камеры; null - лучший доступный </summary>
    public DeviceVideoMode? VideoMode { get; set; }

    /// <summary> Микрофон; null - без звука </summary>
    public string? AudioDeviceId { get; set; }

    /// <summary> Режим микрофона; null - лучший доступный </summary>
    public AudioCapability? AudioMode { get; set; }

    public TranscodingConfig? Transcoding { get; set; }

    /// <summary> Ошибка в самом конфиге, без обращения к устройствам; null - конфиг цельный </summary>
    public string? Validate()
    {
        if (string.IsNullOrWhiteSpace(VideoDeviceId))
            return "не задана камера (VideoDeviceId).";

        if (VideoMode is { PixelFormat: not null, Codec: not null })
            return "в режиме камеры задаётся либо PixelFormat, либо Codec.";

        if (VideoMode?.PixelFormat is not null && Transcoding?.Video is null)
            return "сырые кадры камеры стримятся только с перекодированием (Transcoding.Video).";

        if (AudioDeviceId is not null && Transcoding?.Audio is null)
            return "звук микрофона стримится только с перекодированием (Transcoding.Audio).";

        return null;
    }

    public override SourceConfig Clone() => new DeviceSourceConfig
    {
        Path = Path,
        Enabled = Enabled,
        VideoDeviceId = VideoDeviceId,
        VideoMode = VideoMode?.Clone(),
        AudioDeviceId = AudioDeviceId,
        AudioMode = AudioMode,
        Transcoding = Transcoding?.Clone()
    };
}

/// <summary>
/// Видеорежим камеры в том виде, в каком его отдаёт <c>/devices/{id}</c>: задаётся либо
/// <see cref="PixelFormat"/> (сырые кадры), либо <see cref="Codec"/> (сжатый поток).
/// </summary>
public class DeviceVideoMode
{
    public int Width { get; set; }
    public int Height { get; set; }
    public FramePixelFormat? PixelFormat { get; set; }
    public CodecType? Codec { get; set; }

    /// <summary> null - наибольшая частота режима </summary>
    public double? Fps { get; set; }

    /// <summary> Запрос к устройству; нулевые стороны не ограничивают выбор </summary>
    public VideoModeRequest ToRequest()
    {
        VideoFormat? format = Codec is { } codec ? VideoFormat.Compressed(codec)
            : PixelFormat is { } pixelFormat ? VideoFormat.Raw(pixelFormat)
            : null;
        return new VideoModeRequest(Width > 0 ? Width : null, Height > 0 ? Height : null, format, Fps);
    }

    public DeviceVideoMode Clone() => new()
    {
        Width = Width,
        Height = Height,
        PixelFormat = PixelFormat,
        Codec = Codec,
        Fps = Fps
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
