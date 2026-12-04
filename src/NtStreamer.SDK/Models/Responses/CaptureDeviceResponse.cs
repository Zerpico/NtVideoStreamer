using System.Text.Json.Serialization;

namespace NtStreamer.SDK.Models.Responses;

/// <summary>Тип устройства захвата.</summary>
public enum CaptureDeviceType
{
    Video,
    Audio,
}

/// <summary>Подсистема ОС, через которую идёт захват.</summary>
public enum CaptureBackend
{
    MediaFoundation,
    V4l2,
}

/// <summary>
/// Можно ли отдать видеорежим как есть: сырые кадры (NV12, YUY2, ...) стримятся только с перекодированием.
/// </summary>
public enum VideoFormatKind
{
    Raw,
    Compressed,
}

/// <summary>Устройство захвата (камера, карта захвата, микрофон) в списке устройств.</summary>
public class CaptureDeviceResponse
{
    // Без явного порядка сериализатор ставит поля наследника (CaptureDeviceDetailsResponse) раньше id.

    /// <summary> Стабильный идентификатор, например <c>video-3f9a1c2b5e7d0a14</c> </summary>
    [JsonPropertyOrder(-4)]
    public string Id { get; set; } = "";

    /// <summary> Имя устройства в системе </summary>
    [JsonPropertyOrder(-3)]
    public string Name { get; set; } = "";

    [JsonPropertyOrder(-2)]
    public CaptureDeviceType Type { get; set; }

    [JsonPropertyOrder(-1)]
    public CaptureBackend Backend { get; set; }
}

/// <summary>Устройство захвата вместе с режимами, которые оно умеет отдавать.</summary>
public sealed class CaptureDeviceDetailsResponse : CaptureDeviceResponse
{
    /// <summary> Системный путь устройства - для диагностики </summary>
    public string SystemPath { get; set; } = "";

    public IReadOnlyList<DeviceCapabilityResponse> Capabilities { get; set; } = [];
}

/// <summary>Режим устройства.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(VideoCapabilityResponse), typeDiscriminator: "video")]
[JsonDerivedType(typeof(AudioCapabilityResponse), typeDiscriminator: "audio")]
public abstract class DeviceCapabilityResponse
{
}

/// <summary>Видеорежим: размер и формат кадра со всеми доступными частотами.</summary>
public sealed class VideoCapabilityResponse : DeviceCapabilityResponse
{
    public int Width { get; set; }
    public int Height { get; set; }

    /// <summary> Формат сырых кадров; null для сжатого режима </summary>
    public PixelFormat? PixelFormat { get; set; }

    public VideoFormatKind Kind { get; set; }

    /// <summary> Кодек сжатого режима; null для сырых кадров </summary>
    public CodecType? Codec { get; set; }

    /// <summary> Частоты кадров по убыванию </summary>
    public IReadOnlyList<double> Fps { get; set; } = [];
}

/// <summary>Аудиорежим.</summary>
public sealed class AudioCapabilityResponse : DeviceCapabilityResponse
{
    public SampleRate SampleRate { get; set; }
    public int Channels { get; set; }

    /// <summary> Формат сэмпла как PCM-кодек: <c>pcm_f32le</c>, <c>pcm_s16le</c>, ... </summary>
    public CodecType Codec { get; set; }
}
