using System.Net.WebSockets;
using System.Threading.Channels;

namespace Mse.Tests.TestDoubles;

/// <summary>
/// Minimal <see cref="WebSocket"/> double that captures every sent frame into
/// <see cref="Sent"/>. <see cref="MseWebSocketClient"/> only ever calls the modern
/// <c>SendAsync(ReadOnlyMemory&lt;byte&gt;, ...)</c> overload, which the base
/// <see cref="WebSocket"/> class implements by forwarding to the abstract
/// <see cref="SendAsync(ArraySegment{byte}, WebSocketMessageType, bool, CancellationToken)"/>
/// overload below — so that's the only send path that needs a real implementation.
/// </summary>
internal sealed class FakeWebSocket : WebSocket
{
    public Channel<byte[]> Sent { get; } = Channel.CreateUnbounded<byte[]>();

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
        => throw new NotSupportedException("Not exercised by these tests — MseWebSocketClient never receives.");

    public override Task SendAsync(ArraySegment<byte> buffer, WebSocketMessageType messageType, bool endOfMessage, CancellationToken cancellationToken)
    {
        var copy = buffer.AsSpan(0, buffer.Count).ToArray();
        Sent.Writer.TryWrite(copy);
        return Task.CompletedTask;
    }
}
