using System.Net.WebSockets;
using System.Text.Json;
using NtStreamer.SDK.Models.Responses;
using NtStreamer.SDK.Serialization;

namespace NtStreamer.Http.Controllers;

/// <summary>
/// Общие помощники для MSE-эндпоинтов (fMP4 и WebM): управляющее сообщение о
/// неподдерживаемом кодеке, аккуратное закрытие WebSocket и приём до закрытия.
/// </summary>
internal static class MseEndpointShared
{
    private static readonly TimeSpan CloseHandshakeTimeout = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Сервер готов отдавать поток: сообщаем контейнер и точный MIME (с RFC 6381
    /// codec-строкой), чтобы клиент не разбирал init-сегмент самостоятельно.
    /// </summary>
    public static async Task SendReadyAsync(
        WebSocket socket, string container, string mime, string? selection, CancellationToken ct)
    {
        if (socket.State != WebSocketState.Open)
            return;

        var dto = new MsePlaybackStatusResponse
        {
            Type = "ready",
            Container = container,
            Mime = mime,
            Selection = selection
        };

        var bytes = JsonSerializer.SerializeToUtf8Bytes(dto, NtStreamerJsonContext.Default.MsePlaybackStatusResponse);

        try
        {
            await socket.SendAsync(bytes, WebSocketMessageType.Text, endOfMessage: true, ct);
        }
        catch { /* соединение могло оборваться — не критично */ }
    }

    /// <summary>
    /// Единственное достоверное для сервера сообщение об отказе: он не умеет муксить
    /// кодек(и) канала в данный контейнер. Далее сокет закрывается.
    /// </summary>
    public static async Task SendUnsupportedAsync(
        WebSocket socket, IReadOnlyList<string> codecs, string container, CancellationToken ct)
    {
        if (socket.State != WebSocketState.Open)
            return;

        var dto = new MsePlaybackStatusResponse
        {
            Type = "unsupported",
            Container = container,
            Reason = codecs.Count > 0
                ? $"Сервер не поддерживает воспроизведение кодека {string.Join(", ", codecs)} через {container}"
                : $"Канал не содержит треков, воспроизводимых через {container}",
            Codecs = codecs
        };

        var bytes = JsonSerializer.SerializeToUtf8Bytes(dto, NtStreamerJsonContext.Default.MsePlaybackStatusResponse);

        try
        {
            await socket.SendAsync(bytes, WebSocketMessageType.Text, endOfMessage: true, ct);
        }
        catch { /* соединение могло оборваться — не критично */ }
    }

    public static async Task CloseSocketAsync(WebSocket socket)
    {
        if (socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
        {
            using var closeCts = new CancellationTokenSource(CloseHandshakeTimeout);
            try
            {
                await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, null, closeCts.Token);
            }
            catch { /* ignore */ }
        }
    }

    /// <summary>
    /// Качает приёмную сторону только чтобы поймать закрытие клиентом / смерть сокета —
    /// плеер ничего осмысленного не шлёт назад.
    /// </summary>
    public static async Task ReceiveUntilClosedAsync(WebSocket socket, CancellationToken stopToken)
    {
        var buffer = new byte[1024];
        try
        {
            while (socket.State == WebSocketState.Open && !stopToken.IsCancellationRequested)
            {
                var result = await socket.ReceiveAsync(buffer, stopToken);
                if (result.MessageType == WebSocketMessageType.Close)
                    break;
            }
        }
        catch (OperationCanceledException)
        {
            // stopped by client-side teardown (muxer closed / send failure)
        }
        catch (WebSocketException)
        {
            // client dropped without a clean close handshake
        }
    }
}
