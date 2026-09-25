using System.Text.Json.Serialization;

namespace NtStreamer.SDK.Models.Responses;

/// <summary>
/// Метрики одного трека канала: тип/кодек + разрез по стадиям
/// видео/аудио несут свои метаданные, прочее - generic
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "trackType")]
[JsonDerivedType(typeof(VideoTrackMetricsResponse), typeDiscriminator: "video")]
[JsonDerivedType(typeof(AudioTrackMetricsResponse), typeDiscriminator: "audio")]
[JsonDerivedType(typeof(GenericTrackMetricsResponse), typeDiscriminator: "generic")]
public abstract class TrackMetricsResponse
{
    public int TrackIndex { get; set; }
    public MediaType MediaType { get; set; }
    public CodecType Codec { get; set; }

    /// <summary> Метрики по стадиям (source/decode/encode/channel) </summary>
    public IReadOnlyList<StageMetricsResponse> Stages { get; set; } = Array.Empty<StageMetricsResponse>();
}

public sealed class VideoTrackMetricsResponse : TrackMetricsResponse
{
    public int Width { get; set; }
    public int Height { get; set; }
    public double FrameRate { get; set; }
}

public sealed class AudioTrackMetricsResponse : TrackMetricsResponse
{
    public int SampleRate { get; set; }
    public int Channels { get; set; }
}

public sealed class GenericTrackMetricsResponse : TrackMetricsResponse
{
}
