namespace NtStreamer.Common.Queue;

public class DataQueReader<T> : IDisposable
{
    private readonly DataQueStorage<T> _storage;
    private Action _detachCb;
    private Action<T> _readCb;
    private Func<ClientInfo> _infoCb;
    private Action<ClientInfo> _msgCb;

    public DataQueReader(DataQueStorage<T> storage)
    {
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        SetReadCb(null);
        SetDetachCb(null);
        SetGetInfoCb(null);
        SetMessageCb(null);
    }

    ~DataQueReader() => Dispose();

    public void Dispose()
    {
        OnDetach();
        GC.SuppressFinalize(this);
    }

    public void SetReadCb(Action<T>? cb)
    {
        _readCb = cb ?? (_ => { });
        if (cb != null)
        {
            FlushGop();
        }
    }

    public void SetDetachCb(Action? cb)
    {
        _detachCb = cb ?? (() => { });
    }

    public void SetGetInfoCb(Func<ClientInfo>? cb)
    {
        _infoCb = cb ?? (() => new ClientInfo() { Ip = string.Empty, Protocol = string.Empty });
    }

    public void SetMessageCb(Action<ClientInfo>? cb)
    {
        _msgCb = cb ?? (_ => { });
    }

    internal void OnRead(T data, bool isKey)
    {
        _readCb(data);
    }

    internal void OnMessage(ClientInfo data)
    {
        _msgCb(data);
    }

    internal void OnDetach()
    {
        _detachCb();
    }

    internal ClientInfo GetInfo()
    {
        return _infoCb.Invoke() ?? new ClientInfo() { Ip = string.Empty, Protocol = string.Empty };
    }

    private void FlushGop()
    {
        var cache = _storage.GetCache();
        foreach (var list in cache)
        {
            foreach (var (isKey, data) in list)
            {
                OnRead(data, isKey);
            }
        }
    }
}