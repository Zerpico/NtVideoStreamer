namespace NtStreamer.Core.Models;

/// <summary>Способ доставки потока (транспорт).</summary>
public enum StreamTransport
{
    Unknown,
    Ws,
    Rtsp,
    Http,
    Rtmp,
    Webrtc,
}

/// <summary>Контейнер, в который муксится поток. Null/отсутствие — «сырой» транспорт без контейнера (RTSP).</summary>
public enum StreamContainer
{
    Fmp4,
    Webm,
}
