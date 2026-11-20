using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AndroidX.Media3.DataSource;

namespace NtStreamer.Client.Android.Playback;

internal sealed class WebSocketDataSourceFactory(string url) : Java.Lang.Object, IDataSourceFactory
{
    public IDataSource CreateDataSource() => new WebSocketDataSource(url);
}

/// <summary>
/// ExoPlayer data source over the MSE WebSocket: binary frames are exposed as one continuous stream.
/// The first text frame is ignored; an "unsupported" control message fails the source.
/// </summary>
internal sealed class WebSocketDataSource : BaseDataSource
{
    private const int QueueCapacity = 64;

    private readonly string _url;

    private BlockingCollection<byte[]> _chunks = CreateQueue();
    private ClientWebSocket? _socket;
    private CancellationTokenSource? _cts;
    private byte[]? _current;
    private int _offset;
    private Exception? _error;
    private bool _closing;

    public WebSocketDataSource(string url) : base(true)
    {
        _url = url;
    }

    public override global::Android.Net.Uri? Uri => global::Android.Net.Uri.Parse(_url);

    public override long Open(DataSpec? dataSpec)
    {
        Close();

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
            throw new Java.IO.IOException(exception.Message);
        }

        _ = Task.Run(() => ReadLoopAsync(_socket, _cts.Token));
        return -1;
    }

    public override int Read(byte[]? buffer, int offset, int length)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        if (length == 0)
        {
            return 0;
        }

        while (true)
        {
            if (_current is { } current && _offset < current.Length)
            {
                var count = Math.Min(length, current.Length - _offset);
                Buffer.BlockCopy(current, _offset, buffer, offset, count);
                _offset += count;
                return count;
            }

            _current = null;
            _offset = 0;

            if (_error is { } error)
            {
                throw new Java.IO.IOException(error.Message);
            }

            if (!_chunks.TryTake(out var chunk, Timeout.Infinite))
            {
                return -1;
            }

            _current = chunk;
        }
    }

    public override void Close()
    {
        _closing = true;
        _cts?.Cancel();
        _socket?.Dispose();
        _socket = null;
        _chunks.CompleteAdding();
    }

    private static BlockingCollection<byte[]> CreateQueue() =>
        new(new ConcurrentQueue<byte[]>(), QueueCapacity);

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
                        _error = new Java.IO.IOException(text);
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
