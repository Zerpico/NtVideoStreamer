using System;
using System.Collections.Generic;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace NtStreamer.Client.Desktop.Playback;

/// <summary>
/// WebSocket fMP4 bytes exposed as a blocking <see cref="Stream"/> for FFmpeg's AVIO.
/// The producer never waits: if the fragment queue is full, the oldest fragment is dropped.
/// </summary>
internal sealed class Fmp4WebSocketStream : Stream
{
    private const int FragmentQueueCapacity = 256;

    private readonly string _url;
    private readonly object _gate = new();
    private readonly Queue<byte[]> _fragments = new();
    private readonly SemaphoreSlim _available = new(0, 1);

    private ClientWebSocket? _socket;
    private CancellationTokenSource? _cts;
    private byte[]? _initSegment;
    private bool _initConsumed;
    private bool _completed;
    private byte[]? _current;
    private int _offset;
    private Exception? _error;
    private bool _closing;
    private long _droppedFragments;

    public Fmp4WebSocketStream(string url)
    {
        _url = url;
    }

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;

    public int QueuedMessages
    {
        get
        {
            lock (_gate)
            {
                return _fragments.Count + (!_initConsumed && _initSegment is not null ? 1 : 0);
            }
        }
    }

    public long DroppedFragments => Interlocked.Read(ref _droppedFragments);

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

            byte[]? chunk = null;
            bool completed;

            lock (_gate)
            {
                if (!_initConsumed && _initSegment is not null)
                {
                    chunk = _initSegment;
                    _initConsumed = true;
                }
                else if (_fragments.Count > 0)
                {
                    chunk = _fragments.Dequeue();
                }

                completed = _completed && chunk is null;
            }

            if (chunk is not null)
            {
                _current = chunk;
                continue;
            }

            if (completed)
            {
                return 0;
            }

            _available.Wait();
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

            lock (_gate)
            {
                _completed = true;
                _fragments.Clear();
                _initSegment = null;
                _current = null;
            }

            SignalAvailable();
        }

        base.Dispose(disposing);
    }

    private void Enqueue(byte[] data)
    {
        bool signal = false;

        lock (_gate)
        {
            if (_completed)
            {
                return;
            }

            if (_initSegment is null)
            {
                _initSegment = data;
                signal = true;
            }
            else
            {
                if (_fragments.Count >= FragmentQueueCapacity)
                {
                    _fragments.Dequeue();
                    Interlocked.Increment(ref _droppedFragments);
                }

                signal = _fragments.Count == 0;
                _fragments.Enqueue(data);
            }
        }

        if (signal)
            _available.Release();
    }

    private void SignalAvailable()
    {
        try
        {
            _available.Release();
        }
        catch (SemaphoreFullException)
        {
            // Сигнал уже взведён - читателю и так есть что проверить.
        }
    }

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
                    Enqueue(data);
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
            lock (_gate)
            {
                _completed = true;
            }

            SignalAvailable();
        }
    }
}
