using NtStreamer.SDK.Models;

namespace NtStreamer.SDK.Models.Responses;

/// <summary>
/// Управляющее сообщение MSE-эндпоинта (текстовый WebSocket-фрейм перед бинарным потоком).
///
/// Два случая:
///   * <c>ready</c> — сервер готов отдавать поток; несёт контейнер и MIME с точной
///     RFC 6381 codec-строкой, чтобы клиент не разбирал init-сегмент сам;
///   * <c>unsupported</c> — сервер не умеет отдать канал в запрошенном контейнере;
///     после отправки соединение закрывается.
///
/// Случай «браузер не умеет играть» здесь не покрывается: это определяет только сам
/// браузер (MediaSource.isTypeSupported) — и обрывает соединение на своей стороне.
/// </summary>
public sealed class MsePlaybackStatusResponse
{
    /// <summary>Дискриминатор сообщения: <c>ready</c> | <c>unsupported</c>.</summary>
    public string Type { get; set; } = "unsupported";

    /// <summary>Контейнер потока. Только для <c>ready</c>.</summary>
    public StreamContainer? Container { get; set; }

    /// <summary>Полный MIME для MediaSource, например <c>video/mp4; codecs="avc1.42c01e,mp4a.40.2"</c>.</summary>
    public string? Mime { get; set; }

    /// <summary>
    /// Нормализованный набор треков потока (например <c>"0,1"</c>) — какой поднабор канала
    /// реально муксится. Только для <c>ready</c>.
    /// </summary>
    public string? Selection { get; set; }

    /// <summary>Человекочитаемая причина. Только для <c>unsupported</c>.</summary>
    public string? Reason { get; set; }

    /// <summary>Кодеки канала, не поддержанные сервером в этом контейнере.</summary>
    public IReadOnlyList<CodecType> Codecs { get; set; } = System.Array.Empty<CodecType>();
}
