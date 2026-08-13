using System.Text.Json.Serialization;

namespace NtStreamer.SDK.Models.Responses;

/// <summary>
/// Результат загрузки файла в медиахранилище: идентификатор записи и разобранная
/// информация о контейнере. <see cref="MediaInfo"/> заполняется, если файл удалось
/// распознать как медиа.
/// </summary>
public sealed class UploadFileResponse
{
    /// <summary>Идентификатор записи в хранилище, по нему файл запрашивается обратно.</summary>
    public Guid Id { get; set; }

    /// <summary>Исходное имя файла, с которым он был загружен.</summary>
    public string Filename { get; set; } = "";

    /// <summary>MIME-тип, определённый хранилищем по расширению файла.</summary>
    public string MimeType { get; set; } = "";

    /// <summary>Размер сохранённого файла в байтах.</summary>
    public long Length { get; set; }

    /// <summary>Момент сохранения файла (UTC).</summary>
    public DateTime UploadDate { get; set; }

    /// <summary>Параметры контейнера и дорожек, полученные при разборе файла.</summary>
    public MediaInfoResponse? MediaInfo { get; set; }
}

/// <summary>Сведения о медиаконтейнере целиком.</summary>
public sealed class MediaInfoResponse
{
    /// <summary>Короткое имя формата контейнера: MP4, MKV, MPEG-TS и т.п.</summary>
    public string Format { get; set; } = "";

    /// <summary>Битрейт контейнера в человекочитаемом виде, например "4.5 Mbps".</summary>
    public string Bitrate { get; set; } = "";

    /// <summary>Длительность контейнера в миллисекундах.</summary>
    public long DurationMs { get; set; }

    /// <summary>Дорожки контейнера.</summary>
    public IReadOnlyList<MediaStreamInfoResponse> Streams { get; set; } = [];
}

/// <summary>Базовые сведения о дорожке контейнера.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "streamType")]
[JsonDerivedType(typeof(VideoStreamInfoResponse), typeDiscriminator: "video")]
[JsonDerivedType(typeof(AudioStreamInfoResponse), typeDiscriminator: "audio")]
[JsonDerivedType(typeof(GenericStreamInfoResponse), typeDiscriminator: "generic")]
public abstract class MediaStreamInfoResponse
{
    /// <summary>Имя кодека дорожки: h264, aac и т.п.</summary>
    public string Codec { get; set; } = "";

    /// <summary>Битрейт дорожки в битах в секунду; 0, если контейнер его не сообщает.</summary>
    public long BitRate { get; set; }

    /// <summary>Длительность дорожки в миллисекундах.</summary>
    public long DurationMs { get; set; }
}

/// <summary>Видеодорожка.</summary>
public sealed class VideoStreamInfoResponse : MediaStreamInfoResponse
{
    public int Width { get; set; }
    public int Height { get; set; }
    public double Fps { get; set; }
}

/// <summary>Аудиодорожка.</summary>
public sealed class AudioStreamInfoResponse : MediaStreamInfoResponse
{
    public int SampleRate { get; set; }
    public int Channels { get; set; }
}

/// <summary>Дорожка, не являющаяся видео или аудио: субтитры, данные, вложения.</summary>
public sealed class GenericStreamInfoResponse : MediaStreamInfoResponse
{
}
