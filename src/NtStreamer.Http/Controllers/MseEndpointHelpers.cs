using System.Net.WebSockets;
using System.Text.Json;
using NtStreamer.Core.Abstractions.Telemetry;
using NtStreamer.Core.Models;
using NtStreamer.Core.Models.Delivery;
using NtStreamer.Http.Mappers;
using NtStreamer.SDK.Models.Responses;
using NtStreamer.SDK.Serialization;

namespace NtStreamer.Http.Controllers;

/// <summary>
/// Общие помощники MSE-эндпоинтов (fMP4 и WebM): сообщение о неподдерживаемом
/// кодеке, закрытие WebSocket и приём до закрытия.
/// </summary>
internal static class MseEndpointHelpers
{
    private static readonly TimeSpan CloseHandshakeTimeout = TimeSpan.FromSeconds(2);

    // Единые правила сериализации (camelCase + enum-строки) - тот же набор, что и у REST-слоя.
    private static readonly JsonSerializerOptions JsonOptions = NtStreamerJsonOptions.Create();

    /// <summary>
    /// Сервер готов отдавать поток: шлём контейнер и точный MIME (с RFC 6381
    /// codec-строкой), чтобы клиент не разбирал init-сегмент сам.
    /// </summary>
    public static async Task SendReadyAsync(
        WebSocket socket, StreamContainer container, string mime, string? selection, CancellationToken ct)
    {
        if (socket.State != WebSocketState.Open)
            return;

        try
        {
            var dto = new MsePlaybackStatusResponse
            {
                Type = SupportType.ready,
                Container = EnumDtoMapper.ToSdkStreamContainer(container),
                Mime = mime,
                Selection = selection
            };

            var bytes = JsonSerializer.SerializeToUtf8Bytes(dto, JsonOptions);
            await socket.SendAsync(bytes, WebSocketMessageType.Text, endOfMessage: true, ct);
        }
        catch
        {
            // Соединение могло оборваться или DTO не сериализовался - не критично.
        }
    }

    /// <summary>
    /// Отказ, достоверный для сервера: кодек(и) канала не муксятся в этот контейнер.
    /// Дальше сокет закрывается.
    /// </summary>
    public static async Task SendUnsupportedAsync(
        WebSocket socket, IReadOnlyList<CodecType> codecs, StreamContainer container, CancellationToken ct,
        string? reason = null)
    {
        if (socket.State != WebSocketState.Open)
            return;

        try
        {
            var containerName = container.ToString().ToLowerInvariant();
            var dto = new MsePlaybackStatusResponse
            {
                Type = SupportType.unsupported,
                Container = EnumDtoMapper.ToSdkStreamContainer(container),
                Reason = reason ?? (codecs.Count > 0
                    ? $"Сервер не поддерживает воспроизведение кодека {string.Join(", ", codecs)} через {containerName}"
                    : $"Канал не содержит треков, воспроизводимых через {containerName}"),
                Codecs = codecs.Select(EnumDtoMapper.ToSdkCodecType).ToList()
            };

            var bytes = JsonSerializer.SerializeToUtf8Bytes(dto, JsonOptions);
            await socket.SendAsync(bytes, WebSocketMessageType.Text, endOfMessage: true, ct);
        }
        catch
        {
            // Соединение могло оборваться или DTO не сериализовался - не критично.
        }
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
    /// Читаем приёмную сторону только чтобы поймать закрытие клиентом или смерть сокета -
    /// плеер ничего осмысленного назад не шлёт. Принятые байты идут в входящий трафик.
    /// </summary>
    public static async Task ReceiveUntilClosedAsync(
        WebSocket socket, ConnectionMetricsReporter? connection, CancellationToken stopToken)
    {
        var buffer = new byte[1024];
        try
        {
            while (socket.State == WebSocketState.Open && !stopToken.IsCancellationRequested)
            {
                var result = await socket.ReceiveAsync(buffer, stopToken);
                if (result.Count > 0)
                    connection?.Received(result.Count);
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
