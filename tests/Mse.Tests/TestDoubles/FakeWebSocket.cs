using System.Net.WebSockets;
using System.Threading.Channels;

namespace Mse.Tests.TestDoubles;

/// <summary>
/// Минимальный double <see cref="WebSocket"/>, пишет каждый отправленный кадр в
/// <see cref="Sent"/>. <see cref="MseWebSocketClient"/> использует только современную
/// overload <c>SendAsync(ReadOnlyMemory&lt;byte&gt;, ...)</c>, которую базовый
/// <see cref="WebSocket"/> реализует через абстрактный
/// <see cref="SendAsync(ArraySegment{byte}, WebSocketMessageType, bool, CancellationToken)"/>
/// ниже - только его и нужно реализовать по-настоящему.
/// </summary>
internal sealed class FakeWebSocket : WebSocket
{
    public Channel<byte[]> Sent { get; } = Channel.CreateUnbounded<byte[]>();
    public bool BlockSends { get; init; }
    public TaskCompletionSource SendStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public override WebSocketCloseStatus? CloseStatus => null;
    public override string? CloseStatusDescription => null;
    public override WebSocketState State => WebSocketState.Open;
    public override string? SubProtocol => null;

    public override void Abort() { }

    public override Task CloseAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken)
        => Task.CompletedTask;

    public override Task CloseOutputAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken)
        => Task.CompletedTask;

    public override void Dispose() { }

    public override Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> buffer, CancellationToken cancellationToken)
        => throw new NotSupportedException("Not exercised by these tests - MseWebSocketClient never receives.");

    public override Task SendAsync(ArraySegment<byte> buffer, WebSocketMessageType messageType, bool endOfMessage, CancellationToken cancellationToken)
    {
        SendStarted.TrySetResult();
        if (BlockSends)
            return Task.Delay(Timeout.Infinite, cancellationToken);

        var copy = buffer.AsSpan(0, buffer.Count).ToArray();
        Sent.Writer.TryWrite(copy);
        return Task.CompletedTask;
    }
}
