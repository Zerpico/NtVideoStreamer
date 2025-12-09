namespace NtStreamer.Common.Queue;

public class DataQueStorage<T>
{
    private const int RingMinSize = 32;

    private bool _started = false;
    private bool _haveIdr;
    private int _size;
    private int _maxSize;
    private int _maxGopSize;
    private readonly LinkedList<LinkedList<KeyValuePair<bool,T>>> _dataCache = new();

    public DataQueStorage(int maxSize, int maxGopSize)
    {
        if (maxSize < RingMinSize)
        {
            maxSize = RingMinSize;
        }
        _maxSize = maxSize;
        _maxGopSize = maxGopSize;
        ClearCache();
    }

    private DataQueStorage() { }

    /// <summary> Запись данных кольцевого кэша </summary>
    public void Write(T data, bool isKey = true)
    {
        if (isKey)
        {
            _haveIdr = true;
            _started = true;
            if (_dataCache.Last?.Value.Count > 0)
            {
                _dataCache.AddLast(new LinkedList<KeyValuePair<bool, T>>());
            }
            if (_dataCache.Count > _maxGopSize)
            {
                PopFrontGop();
            }
        }

        if (!_haveIdr && _started)
        {
            return;
        }

        _dataCache.Last?.Value.AddLast(new KeyValuePair<bool, T>(isKey, data));

        if (++_size > _maxSize)
        {
            while (_dataCache.Count > 1)
            {
                PopFrontGop();
            }
            if (_size > _maxSize)
            {
                ClearCache();
            }
        }
    }

    public DataQueStorage<T> Clone()
    {
        var ret = new DataQueStorage<T>
        {
            _size = _size,
            _haveIdr = _haveIdr,
            _started = _started,
            _maxSize = _maxSize,
            _maxGopSize = _maxGopSize
        };

        foreach (var gop in _dataCache)
        {
            var newGop = new LinkedList<KeyValuePair<bool, T>>();
            foreach (var item in gop)
            {
                newGop.AddLast(item);
            }
            ret._dataCache.AddLast(newGop);
        }

        return ret;
    }

    public IReadOnlyCollection<LinkedList<KeyValuePair<bool, T>>> GetCache() => _dataCache;

    public void ClearCache()
    {
        _size = 0;
        _haveIdr = false;
        _dataCache.Clear();
        _dataCache.AddLast(new LinkedList<KeyValuePair<bool, T>>());
    }

    private void PopFrontGop()
    {
        if (_dataCache.Count > 0)
        {
            _size -= _dataCache.First.Value.Count;
            _dataCache.RemoveFirst();
            if (_dataCache.Count == 0)
            {
                _dataCache.AddLast(new LinkedList<KeyValuePair<bool, T>>());
            }
        }
    }
}