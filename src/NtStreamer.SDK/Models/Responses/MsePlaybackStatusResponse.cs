using NtStreamer.SDK.Models;

namespace NtStreamer.SDK.Models.Responses;

/// <summary>
/// Управляющее сообщение MSE-эндпоинта (текстовый WebSocket-фрейм перед бинарным потоком).
/// Два случая: "ready" - сервер готов отдавать поток (контейнер + MIME с точной RFC 6381
/// codec-строкой, чтобы клиент не разбирал init-сегмент сам); "unsupported" - сервер не умеет
/// отдать канал в запрошенном контейнере, после чего соединение закрывается. Случай "браузер
/// не умеет играть" здесь не покрывается: его определяет MediaSource.isTypeSupported на клиенте.
/// </summary>
public sealed class MsePlaybackStatusResponse
{
    /// <summary> ready | unsupported </summary>
    public SupportType Type { get; set; } = SupportType.unsupported;

    /// <summary> Контейнер потока; только для ready </summary>
    public StreamContainer? Container { get; set; }

    /// <summary> MIME для MediaSource, например video/mp4; codecs="avc1.42c01e,mp4a.40.2".
    public string? Mime { get; set; }

    /// <summary> Нормализованный набор треков потока, например "0,1"; только для ready </summary>
    public string? Selection { get; set; }

    /// <summary> Причина; только для unsupported </summary>
    public string? Reason { get; set; }

    /// <summary> Кодеки канала, не поддержанные сервером в этом контейнере </summary>
    public IReadOnlyList<CodecType> Codecs { get; set; } = [];
}

public enum SupportType
{
    ready,
    unsupported
}