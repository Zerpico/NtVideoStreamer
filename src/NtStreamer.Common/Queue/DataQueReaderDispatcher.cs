using NtStreamer.Common.EventLoops;
using System.Collections.Concurrent;

namespace NtStreamer.Common.Queue;

public class DataQueReaderDispatcher<T> : IDisposable
{
    private int _readerSize;
    private readonly Action<int, bool> _onSizeChanged;
    private readonly DataQueStorage<T> _storage;
    private readonly ConcurrentDictionary<IntPtr, WeakReference<DataQueReader<T>>> _readerMap = new();

    internal DataQueReaderDispatcher(DataQueStorage<T> storage, Action<int, bool> onSizeChanged)
    {
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _onSizeChanged = onSizeChanged ?? throw new ArgumentNullException(nameof(onSizeChanged));
        _readerSize = 0;
    }

    ~DataQueReaderDispatcher() => Dispose();

    public void Dispose()
    {
        var readers = new List<DataQueReader<T>>();
        foreach (var kvp in _readerMap)
        {
            if (kvp.Value.TryGetTarget(out var reader))
            {
                readers.Add(reader);
            }
        }
        _readerMap.Clear();

        foreach (var reader in readers)
        {
            reader.OnDetach();
        }

        GC.SuppressFinalize(this);
    }

    public void Write(T data, bool isKey = true)
    {
        CleanupDeadReaders();

        foreach (var kvp in _readerMap)
        {
            if (kvp.Value.TryGetTarget(out var reader))
            {
                reader.OnRead(data, isKey);
            }
        }

        _storage.Write(data, isKey);
    }

    public void SendMessage(ClientInfo data)
    {
        CleanupDeadReaders();

        foreach (var kvp in _readerMap)
        {
            if (kvp.Value.TryGetTarget(out var reader))
            {
                reader.OnMessage(data);
            }
        }
    }

    public DataQueReader<T> Attach(EventLoop loop, bool useCache = true)
    {
        if (!loop.IsCurrent())
        {
            throw new InvalidOperationException("You can attach DataQue only in it's loop thread");
        }

        var storage = useCache ? _storage.Clone() : new DataQueStorage<T>(_storage.GetCache().Count, 1);
        var reader = new DataQueReader<T>(storage);

        var readerPtr = GetReaderPtr(reader);
        _readerMap[readerPtr] = new WeakReference<DataQueReader<T>>(reader);
        Interlocked.Increment(ref _readerSize);
        OnSizeChanged(true);

        reader.SetDetachCb(() =>
        {
            if (_readerMap.TryRemove(readerPtr, out _))
            {
                Interlocked.Decrement(ref _readerSize);
                OnSizeChanged(false);
            }
        });

        return reader;
    }

    public void ClearCache()
    {
        if (_readerSize == 0)
        {
            _storage.ClearCache();
        }
    }

    public List<ClientInfo> GetInfoList(Func<ClientInfo, ClientInfo> onChange)
    {
        var result = new List<ClientInfo>();
        onChange ??= (info => info);

        CleanupDeadReaders();

        foreach (var kvp in _readerMap)
        {
            if (kvp.Value.TryGetTarget(out var reader))
            {
                var info = reader.GetInfo();
                if (!string.IsNullOrEmpty(info.Ip))
                {
                    result.Add(onChange(info));
                }
            }
        }

        return result;
    }

    private void CleanupDeadReaders()
    {
        var deadReaders = new List<IntPtr>();

        foreach (var kvp in _readerMap)
        {
            if (!kvp.Value.TryGetTarget(out _))
            {
                deadReaders.Add(kvp.Key);
            }
        }

        foreach (var ptr in deadReaders)
        {
            if (_readerMap.TryRemove(ptr, out _))
            {
                Interlocked.Decrement(ref _readerSize);
                OnSizeChanged(false);
            }
        }
    }

    private void OnSizeChanged(bool addFlag)
    {
        _onSizeChanged?.Invoke(_readerSize, addFlag);
    }

    private static IntPtr GetReaderPtr(DataQueReader<T> reader)
    {
        return System.Runtime.CompilerServices.Unsafe.As<DataQueReader<T>, IntPtr>(ref reader);
    }
}