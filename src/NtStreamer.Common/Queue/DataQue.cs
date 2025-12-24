using NtStreamer.Common.EventLoops;
using System.Collections.Concurrent;

namespace NtStreamer.Common.Queue;

public class DataQue<T> : IDisposable
{
    private readonly object _mtxMap = new object();
    private int _totalCount;
    private ulong _totalBytes;
    private readonly DataQueStorage<T> _storage;
    private readonly ConcurrentDictionary<int, Action<T, bool>> _onWriteMap = new();
    private readonly Action<int> _onReaderChanged;
    private readonly Dictionary<EventLoop, DataQueReaderDispatcher<T>> _dispatcherMap = new();

    public DataQue(int maxSize = 1024, Action<int>? onReaderChanged = null, int maxGopSize = 1)
    {
        _storage = new DataQueStorage<T>(maxSize, maxGopSize);
        _onReaderChanged = onReaderChanged ?? (_ => { });
        _onReaderChanged(0);
    }

    ~DataQue() => Dispose();

    public void Dispose()
    {
        lock (_mtxMap)
        {
            _dispatcherMap.Clear();
        }
        GC.SuppressFinalize(this);
    }

    public void Write(T data, bool isKey = true)
    {
        foreach (var onWrite in _onWriteMap.Values)
        {
            onWrite(data, isKey);
        }

        lock (_mtxMap)
        {
            foreach (var kvp in _dispatcherMap)
            {
                var dispatcher = kvp.Value;
                var loop = kvp.Key;

                loop.EnqueueAsync(() => dispatcher.Write(data, isKey), false, false);
            }
        }

        _storage.Write(data, isKey);
    }

    public void SendMessage(ClientInfo data)
    {
        lock (_mtxMap)
        {
            foreach (var kvp in _dispatcherMap)
            {
                var dispatcher = kvp.Value;
                var loop = kvp.Key;

                loop.EnqueueAsync(() => dispatcher.SendMessage(data), sync: false, highPriority: false);
            }
        }
    }

    public void AddOnWrite(int key, Action<T, bool> onWrite)
    {
        if (_onWriteMap.TryAdd(key, onWrite))
        {
            OnSizeChanged(null, 1, true);

            if (_storage != null && onWrite != null)
            {
                var cache = _storage.GetCache();
                foreach (var list in cache)
                {
                    foreach (var (isKey, data) in list)
                    {
                        onWrite(data, isKey);
                    }
                }
            }
        }
    }

    public int GetOnWriteSize() => _onWriteMap.Count;

    public void DelOnWrite(int key)
    {
        if (_onWriteMap.TryRemove(key, out _))
        {
            OnSizeChanged(null, 1, false);
        }
    }



    public void AddBytes(int bytes)
    {
        Interlocked.Add(ref _totalBytes, (ulong)bytes);
    }

    public ulong GetBytes() => _totalBytes;

    public DataQueReader<T> Attach(EventLoop loop, bool useCache = true)
    {
        DataQueReaderDispatcher<T> dispatcher;

        lock (_mtxMap)
        {
            if (!_dispatcherMap.TryGetValue(loop, out dispatcher))
            {
                var onSizeChanged = new Action<int, bool>((size, addFlag) =>
                {
                    loop.EnqueueAsync(() => OnSizeChanged(loop, size, addFlag), sync: false, highPriority: false);
                });

                dispatcher = new DataQueReaderDispatcher<T>(_storage.Clone(), onSizeChanged);
                _dispatcherMap[loop] = dispatcher;
            }
        }

        return dispatcher.Attach(loop, useCache);
    }

    public int ReaderCount() => _totalCount;

    public void ClearCache()
    {
        lock (_mtxMap)
        {
            _storage.ClearCache();
            foreach (var kvp in _dispatcherMap)
            {
                var dispatcher = kvp.Value;
                var loop = kvp.Key;

                loop.EnqueueAsync(() => dispatcher.ClearCache(), sync: false, highPriority: false);
            }
        }
    }

    public void GetInfoList(Action<List<ClientInfo>> cb, Func<ClientInfo, ClientInfo> onChange = null)
    {
        if (cb == null) return;

        onChange ??= (info => info);

        lock (_mtxMap)
        {
            if (_dispatcherMap.Count == 0)
            {
                cb(new List<ClientInfo>());
                return;
            }

            var infoLists = new List<List<ClientInfo>>();
            var completedCount = 0;
            var totalDispatchers = _dispatcherMap.Count;

            foreach (var kvp in _dispatcherMap)
            {
                var dispatcher = kvp.Value;
                var loop = kvp.Key;

                loop.EnqueueAsync(() =>
                {
                    var list = dispatcher.GetInfoList(onChange);
                    lock (infoLists)
                    {
                        infoLists.Add(list);
                        completedCount++;

                        if (completedCount == totalDispatchers)
                        {
                            var result = new List<ClientInfo>();
                            foreach (var infoList in infoLists)
                            {
                                result.AddRange(infoList);
                            }
                            cb(result);
                        }
                    }
                }, sync: false, highPriority: false);
            }
        }
    }

    private void OnSizeChanged(EventLoop loop, int size, bool addFlag)
    {
        if (size == 0 && loop != null)
        {
            lock (_mtxMap)
            {
                _dispatcherMap.Remove(loop);
            }
        }

        if (addFlag)
        {
            Interlocked.Increment(ref _totalCount);
        }
        else
        {
            Interlocked.Decrement(ref _totalCount);
        }

        _onReaderChanged?.Invoke(_totalCount);
    }
}
