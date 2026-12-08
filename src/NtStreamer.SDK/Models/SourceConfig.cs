using System.Text.Json.Serialization;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.SDK.Models;

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(FileSourceConfig), typeDiscriminator: "file")]
[JsonDerivedType(typeof(GeneratorSourceConfig), typeDiscriminator: "generator")]
[JsonDerivedType(typeof(DeviceSourceConfig), typeDiscriminator: "device")]
public abstract class SourceConfig
{
    public required string Path { get; set; }
    public bool Enabled { get; set; } = true;
}

public sealed class FileSourceConfig : SourceConfig
{
    /// <summary>
    /// Файл, который стримит канал: идентификатор записи медиахранилища
    /// (<c>GET /api/v1/storage/files/{id}</c>).
    /// </summary>
    /// <remarks>
    /// Поле обязательно - другой способ указать файл (путь на диске сервера) из контракта убран: клиент
    /// не знает файловой системы сервера, а файл, положенный в обход хранилища, никто не опишет и не
    /// отдаст для воспроизведения. <c>null</c> остаётся возможным только на входе из сервера: так
    /// выглядит канал, заведённый прежним способом, - его конфиг лежит в <c>server_config.json</c> и
    /// продолжает запускаться. Такой канал редактор показывает как «файл не выбран», и первое же
    /// сохранение переводит его на хранилище.
    /// </remarks>
    public required Guid? StorageFileId { get; set; }

    /// <summary>Параметры перекодирования; null - файл отдаётся как есть (только demux).</summary>
    public TranscodingConfig? Transcoding { get; set; }
}

public sealed class GeneratorSourceConfig : SourceConfig
{
    public int Width { get; set; } = 640;
    public int Height { get; set; } = 480;
    public int Fps { get; set; } = 25;
    public FrameGeneratorType Pattern { get; set; } = FrameGeneratorType.Box;

    public CodecType? VideoCodec { get; set; }

    /// <summary>Целевой средний видеобитрейт, бит/с; задаётся вместе с MaxBitrate для CBR.</summary>
    public int? Bitrate { get; set; }

    /// <summary>Потолок видеобитрейта, бит/с; для CBR равен Bitrate.</summary>
    public int? MaxBitrate { get; set; }

    /// <summary>Качество видео 0..100; несовместимо с заданным битрейтом.</summary>
    public int? Quality { get; set; }
}

/// <summary>
/// Камера и, по желанию, микрофон (<c>GET /api/v1/devices</c>). Сырые кадры стримятся только
/// с <see cref="TranscodingConfig.Video"/>, микрофон - только с <see cref="TranscodingConfig.Audio"/>.
/// </summary>
public sealed class DeviceSourceConfig : SourceConfig
{
    public required string VideoDeviceId { get; set; }

    /// <summary>Режим камеры; null - лучший доступный.</summary>
    public DeviceVideoMode? VideoMode { get; set; }

    /// <summary>Микрофон; null - без звука.</summary>
    public string? AudioDeviceId { get; set; }

    /// <summary>Режим микрофона из <c>/devices/{id}</c>; null - ближайший к целевому формату звука.</summary>
    public AudioCapabilityResponse? AudioMode { get; set; }

    public TranscodingConfig? Transcoding { get; set; }
}

/// <summary>
/// Видеорежим камеры из <c>/devices/{id}</c>: задаётся либо <see cref="PixelFormat"/> (сырые кадры),
/// либо <see cref="Codec"/> (сжатый поток).
/// </summary>
public sealed class DeviceVideoMode
{
    public int Width { get; set; }
    public int Height { get; set; }
    public PixelFormat? PixelFormat { get; set; }
    public CodecType? Codec { get; set; }

    /// <summary>null - наибольшая частота режима.</summary>
    public double? Fps { get; set; }
}

public enum FrameGeneratorType
{
    Box = 0,
    TvTest = 1,
    MovingBall = 2,
    Checkerboard = 3,
    ScrollingBars = 4
}

public class TranscodingConfig
{
    public VideoTranscodeConfig? Video { get; set; }
    public AudioTranscodeConfig? Audio { get; set; }
    public List<FilterConfig>? Filters { get; set; } = [];

    public TranscodingConfig Clone() => new()
    {
        Video = Video?.Clone(),
        Audio = Audio?.Clone(),
        Filters = Filters == null ? null : [.. Filters.Select(f => f.Clone())]
    };
}

public class VideoTranscodeConfig
{
    public CodecType Codec { get; set; } = CodecType.H264;

    /// <summary>Целевая ширина: пусто или 0 - как в источнике, -1 - по пропорции второй стороны,
    /// 0..1 - доля источника, больше 1 - пиксели. Разбор - в <see cref="TranscodeCatalog.Unit"/>.</summary>
    public double? Width { get; set; }

    /// <summary>Целевая высота; значения те же, что у <see cref="Width"/>.</summary>
    public double? Height { get; set; }

    /// <summary>Целевой битрейт, бит/с - среднее за всю передачу.</summary>
    public int? Bitrate { get; set; }

    /// <summary>Потолок битрейта, бит/с: равный <see cref="Bitrate"/> - поток постоянный, больший -
    /// переменный в пределах потолка; пусто - пики не ограничены.</summary>
    public int? MaxBitrate { get; set; }

    /// <summary>Качество 0..100 (выше = лучше); задано - оба битрейта не читаются.</summary>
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

public class AudioTranscodeConfig
{
    public CodecType Codec { get; set; } = CodecType.AAC;
    public SampleRate SampleRate { get; set; } = SampleRate.Hz48000;
    public int Channels { get; set; } = 2;
    public int? Bitrate { get; set; }

    public AudioTranscodeConfig Clone() => new()
    {
        Codec = Codec,
        SampleRate = SampleRate,
        Channels = Channels,
        Bitrate = Bitrate
    };
}

public class FilterConfig
{
    public FilterConfig Clone() => new();
}
