namespace NtStreamer.SDK.Models;

/// <summary>Транспорт доставки потока (клиентский контракт).</summary>
public enum StreamTransport
{
    Unknown,
    Ws,
    Rtsp,
    Http,
    Rtmp,
    Webrtc,
}

/// <summary>Контейнер доставки; отсутствие - "сырой" транспорт без контейнера (RTSP).</summary>
public enum StreamContainer
{
    Fmp4,
    Webm,
}
