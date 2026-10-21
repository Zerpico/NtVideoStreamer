using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace NtStreamer.Client.Desktop.Playback;

/// <summary>WebSocket fMP4 stream exposed as a blocking <see cref="Stream"/> for FFmpeg's AVIO.</summary>
internal sealed class Fmp4WebSocketStream : Stream
{
    private readonly string _url;

    private BlockingCollection<byte[]> _chunks = CreateQueue();
    private ClientWebSocket? _socket;
    private CancellationTokenSource? _cts;
    private byte[]? _current;
    private int _offset;
    private Exception? _error;
    private bool _closing;

    public Fmp4WebSocketStream(string url)
    {
        _url = url;
    }

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;

    /// <summary>Messages received but not yet taken by the demuxer/decoder.</summary>
    public int QueuedMessages => _chunks.Count;
    public override long Length => throw new NotSupportedException();
    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public void Connect()
    {
        if (_socket is not null)
        {
            return;
        }

        _chunks = CreateQueue();
        _current = null;
        _offset = 0;
        _error = null;
        _closing = false;
        _cts = new CancellationTokenSource();
        _socket = new ClientWebSocket();

        try
        {
            _socket.ConnectAsync(new Uri(_url), _cts.Token).GetAwaiter().GetResult();
        }
        catch (Exception exception)
        {
            throw new IOException(exception.Message, exception);
        }

        _ = Task.Run(() => ReadLoopAsync(_socket, _cts.Token));
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        if (count == 0)
        {
            return 0;
        }

        while (true)
        {
            if (_current is { } current && _offset < current.Length)
            {
                var copied = Math.Min(count, current.Length - _offset);
                Buffer.BlockCopy(current, _offset, buffer, offset, copied);
                _offset += copied;
                return copied;
            }

            _current = null;
            _offset = 0;

            if (_error is { } error)
            {
                throw new IOException(error.Message, error);
            }

            if (!_chunks.TryTake(out var chunk, Timeout.Infinite))
            {
                return 0;
            }

            _current = chunk;
        }
    }

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _closing = true;
            _cts?.Cancel();
            _socket?.Dispose();
            _socket = null;
            _chunks.CompleteAdding();
        }

        base.Dispose(disposing);
    }

    private static BlockingCollection<byte[]> CreateQueue() =>
        new(new ConcurrentQueue<byte[]>());

    private async Task ReadLoopAsync(ClientWebSocket socket, CancellationToken ct)
    {
        var buffer = new byte[64 * 1024];
        using var message = new MemoryStream();

        try
        {
            while (!ct.IsCancellationRequested)
            {
                WebSocketReceiveResult result =
                    await socket.ReceiveAsync(new ArraySegment<byte>(buffer), ct).ConfigureAwait(false);

                if (result.MessageType == WebSocketMessageType.Close)
                {
                    break;
                }

                if (result.MessageType == WebSocketMessageType.Text)
                {
                    var text = Encoding.UTF8.GetString(buffer, 0, result.Count);
                    if (text.Contains("\"unsupported\"", StringComparison.Ordinal))
                    {
                        _error = new IOException(text);
                        break;
                    }

                    continue;
                }

                message.Write(buffer, 0, result.Count);
                if (!result.EndOfMessage)
                {
                    continue;
                }

                var data = message.ToArray();
                message.SetLength(0);
                if (data.Length > 0)
                {
                    _chunks.Add(data);
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (ObjectDisposedException) when (_closing)
        {
        }
        catch (Exception exception)
        {
            if (!_closing)
            {
                _error = exception;
            }
        }
        finally
        {
            _chunks.CompleteAdding();
        }
    }
}
