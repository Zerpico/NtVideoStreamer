namespace NtStreamer.SDK.Models.Responses;

/// <summary>
/// Готовая ссылка на поток канала для одного протокола — её можно скопировать
/// и открыть в плеере как есть.
/// </summary>
public sealed class StreamLinkResponse
{
    /// <summary>Протокол в нижнем регистре: <c>rtsp</c>, далее <c>rtmp</c>, <c>webrtc</c> и т.д.</summary>
    public string Protocol { get; set; } = "";

    /// <summary>Полный URL вида <c>rtsp://192.168.1.10:8554/live/ch0</c>.</summary>
    public string Url { get; set; } = "";
}
