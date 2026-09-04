namespace NtStreamer.SDK.Models.Responses;

/// <summary>
/// Управляющее сообщение MSE-эндпоинта. Отправляется текстовым WebSocket-фреймом
/// в единственном достоверном для сервера случае: канал не содержит ни одного трека,
/// который сервер умеет муксить в fMP4. После отправки сервер закрывает соединение.
///
/// Случай «браузер не умеет играть кодек» здесь не покрывается — это определяет только
/// сам браузер (MediaSource.isTypeSupported) на стороне фронтенда.
/// </summary>
public sealed class MsePlaybackStatusResponse
{
    /// <summary>Дискриминатор сообщения. Всегда <c>"unsupported"</c>.</summary>
    public string Type { get; set; } = "unsupported";

    /// <summary>Человекочитаемая причина (для лога/подсказки).</summary>
    public string Reason { get; set; } = "";

    /// <summary>Имена кодеков (CodecType) канала, которые сервер не муксит в fMP4.</summary>
    public IReadOnlyList<string> Codecs { get; set; } = System.Array.Empty<string>();
}
