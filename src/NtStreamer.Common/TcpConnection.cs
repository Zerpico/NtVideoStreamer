using NtStreamer.Common.Buffers;
using NtStreamer.Common.EventLoops;
using System.Net;
using System.Net.Sockets;

namespace NtStreamer.Common;

public abstract class TcpConnection : IDisposable
{
    public delegate void CloseCallback(TcpConnection connection);

    protected readonly EventLoop _loop;
    protected readonly Socket _socket;
    protected CloseCallback? _closeCb;

    public DateTime CreateTime { get; protected set; }

    protected TcpConnection(EventLoop loop, Socket socket)
    {
        _loop = loop ?? throw new ArgumentNullException(nameof(loop));
        _socket = socket ?? throw new ArgumentNullException(nameof(socket));
        CreateTime = DateTime.UtcNow;
    }

    public virtual void OnRecv(StreamBuffer buffer, SocketAddress address)
    {
        OnRead(buffer, address);
    }

    public virtual void OnRead(StreamBuffer buffer, SocketAddress address)
    {
        // Базовая реализация - логирование
        System.Diagnostics.Debug.WriteLine("TCP connection read packet");
    }

    public virtual void OnError(string errorMessage)
    {
        System.Diagnostics.Debug.WriteLine($"TCP connection error: {errorMessage}");
        Close();
    }

    public virtual void OnManager()
    {
        System.Diagnostics.Debug.WriteLine("TCP connection manager");
    }

    public virtual void Init() { }

    public virtual void Close()
    {
        if (_closeCb != null)
        {
            var self = this;
            if (_loop.IsCurrent)
            {
                _closeCb(self);
            }
            else
            {
                _loop.EnqueueAsync(() => _closeCb(self), true);
            }
        }
    }

    public virtual async Task<int> SendAsync(byte[] data)
    {
        if (_socket.Connected)
        {
            return await _socket.SendAsync(new ArraySegment<byte>(data), SocketFlags.None);
        }
        return -1;
    }

    public virtual int Send(byte[] data)
    {
        if (_socket.Connected)
        {
            return _socket.Send(data);
        }
        return -1;
    }

    public void SetCloseCallback(CloseCallback cb) => _closeCb = cb;
    public Socket GetSocket() => _socket;

    public virtual void Dispose()
    {
        _socket?.Dispose();
    }
}