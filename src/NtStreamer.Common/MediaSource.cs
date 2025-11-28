using NtStreamer.Common.Buffers;
using NtStreamer.Common.EventLoops;
using System.Collections.Concurrent;

namespace NtStreamer.Common;

public enum SourceStatus
{
    Waiting = 0,
    Init,
    Available,
    Uninit
}

public abstract class MediaSource : IDisposable
{
    #region Статические члены
    private static readonly object _totalSourceLock = new object();
    private static readonly Dictionary<string, MediaSource> _totalSource = new Dictionary<string, MediaSource>();
    private static readonly Dictionary<string, MediaClient> _mapPlayer = new Dictionary<string, MediaClient>();

    private static readonly object _registerLock = new object();
    private static readonly Dictionary<string, List<Action>> _mapRegisterEvent = new Dictionary<string, List<Action>>();

    public static MediaSource Get(string uri, string vhost)
    {
        if (string.IsNullOrEmpty(uri) || string.IsNullOrEmpty(vhost))
            return null;

        lock (_totalSourceLock)
        {
            string key = $"{uri}_{vhost}";
            return _totalSource.TryGetValue(key, out var source) ? source : null;
        }
    }

    public static MediaSource Get(string uri, string vhost, string protocol, string type)
    {
        var source = Get(uri, vhost);
        if (source != null && source.GetProtocol() == protocol && source.GetMediaType() == type)
        {
            return source;
        }
        return source?.GetFromOrigin(protocol, type);
    }

    public static Dictionary<string, MediaSource> GetAllSource()
    {
        lock (_totalSourceLock)
        {
            return new Dictionary<string, MediaSource>(_totalSource);
        }
    }

    public static MediaSource GetOrCreate(string uri, string vhost, string protocol, string type, Func<MediaSource> create)
    {
        if (string.IsNullOrEmpty(uri) || string.IsNullOrEmpty(vhost))
            return null;

        lock (_totalSourceLock)
        {
            string key = $"{uri}_{vhost}";

            if (!_totalSource.TryGetValue(key, out var src) || src == null)
            {
                if (create != null)
                {
                    src = create();
                    _totalSource[key] = src;
                    src._status = SourceStatus.Init;
                }
            }
            else if (src._status == SourceStatus.Waiting)
            {
                src._status = SourceStatus.Init;
            }

            return src;
        }
    }

    public static async Task GetOrCreateAsync(string uri, string vhost, string protocol, string type,
        Action<MediaSource?> callback, Func<MediaSource?>? create, object connKey)
    {
        if (string.IsNullOrEmpty(uri) || string.IsNullOrEmpty(vhost))
        {
            callback(null);
            return;
        }

        string key = $"{uri}_{vhost}";
        var loop = EventLoop.CurrentLoop;

        // Упрощенная реализация асинхронного получения
        await Task.Run(() =>
        {
            MediaSource? source;
            lock (_totalSourceLock)
            {
                _totalSource.TryGetValue(key, out source);
            }

            if (source != null)
            {
                if (source._status == SourceStatus.Available)
                {
                    if (source.GetProtocol() == protocol && source.GetMediaType() == type)
                    {
                        source.AddConnection(connKey);
                        callback(source);
                        return;
                    }
                }
                else
                {
                    // Источник еще не готов
                    source.AddOnReady(connKey, () =>
                    {
                        loop.Async(() => GetOrCreateAsync(uri, vhost, protocol, type, callback, create, connKey), true);
                    });
                    return;
                }
            }

            // Создание нового источника
            if (create != null)
            {
                source = create();
                if (source == null)
                {
                    callback(null);
                    return;
                }
                lock (_totalSourceLock)
                {
                    _totalSource[key] = source;
                }
                source._status = SourceStatus.Init;
                source.AddConnection(connKey);
                callback(source);
            }
            else
            {
                callback(null);
            }
        });
    }

    public static void Release(string uri, string vhost)
    {
        lock (_totalSourceLock)
        {
            string key = $"{uri}_{vhost}";
            _totalSource.Remove(key);
        }
    }
    #endregion

    #region Экземплярные члены
    protected bool _origin = false;
    protected bool _isPush = true;
    protected DateTime _createTime;
    protected SourceStatus _status = SourceStatus.Waiting;
    protected UrlParser _urlParser;
    protected EventLoop _loop;
    protected WeakReference<MediaSource> _originSrc;

    // Используем идентификаторы для избежания циклических ссылок
    protected readonly HashSet<string> _sinkIds = new HashSet<string>();
    protected readonly HashSet<string> _sourceIds = new HashSet<string>();
    protected readonly Dictionary<int, TrackInfo> MapTrackInfo = new Dictionary<int, TrackInfo>();

    private readonly object _trackInfoLock = new object();
    private readonly Dictionary<int, TrackInfo> _mapLockTrackInfo = new Dictionary<int, TrackInfo>();

    // Глобальный реестр для разрешения идентификаторов
    private static readonly ConcurrentDictionary<string, WeakReference<MediaSource>> _globalRegistry
        = new ConcurrentDictionary<string, WeakReference<MediaSource>>();

    // Приватные поля
    private Guid _uuid = Guid.NewGuid();
    private string _id => _uuid.ToString();
    private bool _hasReady = false;
    private bool _hasAudio = false;
    private bool _hasVideo = false;
    private bool _videoReady = false;
    private bool _audioReady = false;
    private bool _stage500Ms = true;
    private int _audioStampMode = 0;
    private int _videoStampMode = 0;
    private float _bitrate = 0;
    private ulong _lastBytes5s = 0;
    private readonly Dictionary<object, int> _mapConnection = new Dictionary<object, int>();
    private readonly Dictionary<string, MediaClient> _mapPusher = new Dictionary<string, MediaClient>();
    private readonly Dictionary<object, Action> _mapOnReadyFunc = new Dictionary<object, Action>();
    private readonly Dictionary<object, Action> _mapOnDetachFunc = new Dictionary<object, Action>();
    private readonly List<FrameBuffer> _frameList = new List<FrameBuffer>();
    private readonly object _streamSourceLock = new object();
    private readonly Dictionary<string, Dictionary<string, WeakReference<MediaSource>>> _streamSource
        = new Dictionary<string, Dictionary<string, WeakReference<MediaSource>>>();

    protected MediaSource(UrlParser urlParser, EventLoop loop = null)
    {
        _urlParser = urlParser ?? throw new ArgumentNullException(nameof(urlParser));
        _loop = loop;
        _createTime = DateTime.UtcNow;

        // Регистрируем в глобальном реестре
        _globalRegistry[_id] = new WeakReference<MediaSource>(this);
    }

    public string Id => _id;
    public Guid Uui => _uuid;

    #region Управление связями через идентификаторы
    public virtual void AddSink(MediaSource sink)
    {
        if (sink != null)
        {
            _sinkIds.Add(sink.Id);
        }
    }

    public virtual void RemoveSink(MediaSource sink)
    {
        if (sink != null)
        {
            _sinkIds.Remove(sink.Id);
        }
    }

    public virtual void AddSource(MediaSource source)
    {
        if (source != null)
        {
            _sourceIds.Add(source.Id);
        }
    }

    public virtual void RemoveSource(MediaSource source)
    {
        if (source != null)
        {
            _sourceIds.Remove(source.Id);
        }
    }

    public IEnumerable<MediaSource> GetSinks() => GetMediaSourcesFromIds(_sinkIds);
    public IEnumerable<MediaSource> GetSources() => GetMediaSourcesFromIds(_sourceIds);

    private IEnumerable<MediaSource> GetMediaSourcesFromIds(IEnumerable<string> ids)
    {
        return ids.Select(id => _globalRegistry.TryGetValue(id, out var wr) && wr.TryGetTarget(out var target) ? target : null)
                 .Where(x => x != null)
                 .ToList();
    }
    #endregion

    #region Абстрактные методы
    public abstract int PlayerCount();
    public abstract ulong GetBytes();
    public abstract void GetClientList(Action<List<ClientInfo>> callback);
    #endregion

    #region Виртуальные методы
    public virtual void AddTrack(TrackInfo track)
    {
        if (track == null) return;

        if (track.TrackType == "video")
        {
            _hasVideo = true;
        }
        else if (track.TrackType == "audio")
        {
            _hasAudio = true;
        }

        MapTrackInfo[track.Index] = track;
        track.SetUrlParser(_urlParser);

        lock (_trackInfoLock)
        {
            _mapLockTrackInfo[track.Index] = track;
        }
    }

    public virtual void OnFrame(FrameBuffer frame)
    {
        if (!_hasReady)
        {
            _frameList.Add(frame);
            if (_frameList.Count > 100)
            {
                _frameList.Clear();
            }
        }

        // Упрощенная логика готовности треков
        if (frame.TrackType == (int)TrackType.Video)
        {
            _videoReady = _hasVideo;
        }
        else if (frame.TrackType == (int)TrackType.Audio)
        {
            _audioReady = _hasAudio;
        }

        if (_videoReady && _audioReady && !_hasReady)
        {
            OnReady();
        }
    }

    public virtual void OnReaderChanged(int size)
    {
        if (!IsReady()) return;

        if (size == 0 && _origin)
        {
            // Запланировать освобождение если нет читателей
            _loop?.AddTimerTask(5000, () =>
            {
                if (_mapConnection.Count == 0 && GetSinks().Count() == 0)
                {
                    Release();
                }
            });
        }
    }

    public virtual void OnReady()
    {
        if (_hasReady) return;
        _hasReady = true;

        // Уведомление о готовности
        var statusInfo = new StreamStatusInfo()
        {
            IsOrigin = IsOrigin(),
            Protocol = GetProtocol(),
            Path = GetPath(),
            Vhost = GetVhost(),
            Type = GetMediaType(),
            Status = "on",
            Action = _isPush ? "push" : "pull",
            ErrorCode = "200"
        };

        HookManager.Instance?.GetHook(HookBase.MEDIA_HOOK)?.OnStreamStatus(statusInfo);

        // Уведомление зарегистрированных обработчиков
        lock (_mapOnReadyFunc)
        {
            _status = SourceStatus.Available;
            foreach (var func in _mapOnReadyFunc.Values)
            {
                func();
            }
            _mapOnReadyFunc.Clear();
        }

        // Уведомление sink'ов
        foreach (var sink in GetSinks())
        {
            sink.OnReady();
        }

        // Обработка накопленных фреймов
        if (_frameList.Count > 0)
        {
            foreach (var frame in _frameList)
            {
                OnFrame(frame);
            }
            _frameList.Clear();
        }
    }

    public virtual MediaSource GetFromOrigin(string protocol, string type)
    {
        if (!_origin)
        {
            var origin = GetOrigin();
            if (origin != null)
            {
                return origin.GetStreamSource(protocol, type);
            }
            return null;
        }
        else
        {
            return GetStreamSource(protocol, type);
        }
    }

    public virtual void SetAudioStampMode(int mode) { _audioStampMode = mode; }
    public virtual int GetAudioStampMode() { return _audioStampMode; }
    public virtual void SetVideoStampMode(int mode) { _videoStampMode = mode; }
    public virtual int GetVideoStampMode() { return _videoStampMode; }

    public virtual bool GetOrCreateAsync(string protocol, string type,
        Action<MediaSource> callback, Func<MediaSource> create, object key)
    {
        var source = GetStreamSource(protocol, type);
        if (source != null && source._status >= SourceStatus.Available)
        {
            callback(source);
            source.AddConnection(key);
            return true;
        }

        if (source != null)
        {
            source.AddConnection(key);
            source.AddOnReady(key, () => callback(source));
            return true;
        }

        // Создание нового источника
        var newSource = create();
        if (newSource != null)
        {
            SetStreamSource(protocol, type, newSource);
            newSource.SetLoop(_loop);
            newSource.AddConnection(key);
            callback(newSource);
        }
        else
        {
            callback(null);
        }

        return true;
    }

    public virtual int TotalPlayerCount()
    {
        int total = PlayerCount();

        var muxerSources = GetMuxerSource();
        foreach (var protocolDict in muxerSources.Values)
        {
            foreach (var sourceRef in protocolDict.Values)
            {
                if (sourceRef.TryGetTarget(out var source))
                {
                    total += source.PlayerCount();
                }
            }
        }

        return total;
    }
    #endregion

    #region Управление состоянием
    public void SetStatus(SourceStatus status) => _status = status;
    public SourceStatus GetStatus() => _status;
    public void SetOrigin() => _origin = true;
    public void SetAction(bool isPush) => _isPush = isPush;
    public bool GetAction() => _isPush;

    public void SetOrigin(MediaSource source) => _originSrc = new WeakReference<MediaSource>(source);
    public MediaSource GetOrigin() => _originSrc?.TryGetTarget(out var target) == true ? target : null;
    public bool IsOrigin() => _origin;

    public void SetLoop(EventLoop loop) => _loop = loop;
    public EventLoop GetLoop() => _loop;

    public string GetProtocol() => _urlParser?.Protocol ?? string.Empty;
    public string GetMediaType() => _urlParser?.Type ?? string.Empty;
    public string GetPath() => _urlParser?.Path ?? string.Empty;
    public string GetVhost() => _urlParser?.Vhost ?? string.Empty;
    public DateTime GetCreateTime() => _createTime;
    public bool IsReady() => _hasReady;

    public void AddConnection(object key)
    {
        lock (_mapConnection)
        {
            _mapConnection[key] = 1;
        }
    }

    public void RemoveConnection(object key)
    {
        lock (_mapConnection)
        {
            _mapConnection.Remove(key);
        }
    }

    public void AddOnReady(object key, Action func)
    {
        lock (_mapOnReadyFunc)
        {
            if (_status == SourceStatus.Available)
            {
                func();
                return;
            }
            _mapOnReadyFunc[key] = func;
        }
    }

    public void RemoveOnReady(object key)
    {
        lock (_mapOnReadyFunc)
        {
            _mapOnReadyFunc.Remove(key);
        }
    }

    public void AddOnDetach(object key, Action func)
    {
        lock (_mapOnDetachFunc)
        {
            _mapOnDetachFunc[key] = func;
        }
    }

    public void RemoveOnDetach(object key)
    {
        lock (_mapOnDetachFunc)
        {
            _mapOnDetachFunc.Remove(key);
        }
    }

    public Dictionary<int, TrackInfo> GetTrackInfo()
    {
        lock (_trackInfoLock)
        {
            return new Dictionary<int, TrackInfo>(_mapLockTrackInfo);
        }
    }
    #endregion

    #region Управление StreamSource
    private MediaSource GetStreamSource(string protocol, string type)
    {
        lock (_streamSourceLock)
        {
            if (_streamSource.TryGetValue(protocol, out var typeDict) &&
                typeDict.TryGetValue(type, out var sourceRef))
            {
                return sourceRef.TryGetTarget(out var source) ? source : null;
            }
            return null;
        }
    }

    private void SetStreamSource(string protocol, string type, MediaSource source)
    {
        lock (_streamSourceLock)
        {
            if (!_streamSource.ContainsKey(protocol))
            {
                _streamSource[protocol] = new Dictionary<string, WeakReference<MediaSource>>();
            }
            _streamSource[protocol][type] = new WeakReference<MediaSource>(source);
        }
    }

    public Dictionary<string, Dictionary<string, WeakReference<MediaSource>>> GetMuxerSource()
    {
        lock (_streamSourceLock)
        {
            return new Dictionary<string, Dictionary<string, WeakReference<MediaSource>>>(_streamSource);
        }
    }
    #endregion

    #region Освобождение ресурсов
    public virtual void Release()
    {
        // Освобождение из глобального реестра
        Release(_urlParser.Path, _urlParser.Vhost);

        // Уведомление обработчиков
        lock (_mapOnDetachFunc)
        {
            foreach (var func in _mapOnDetachFunc.Values)
            {
                func();
            }
            _mapOnDetachFunc.Clear();
        }

        // Очистка связей
        foreach (var sink in GetSinks())
        {
            sink.Release();
        }
        _sinkIds.Clear();
        _sourceIds.Clear();

        // Очистка stream source
        lock (_streamSourceLock)
        {
            _streamSource.Clear();
        }

        // Очистка других коллекций
        _mapConnection.Clear();
        _mapPusher.Clear();
        _mapOnReadyFunc.Clear();
        MapTrackInfo.Clear();
        _mapLockTrackInfo.Clear();
        _frameList.Clear();
    }

    public void Dispose()
    {
        Release();
        _globalRegistry.TryRemove(_id, out _);
        GC.SuppressFinalize(this);
    }

    ~MediaSource()
    {
        Dispose();
    }
    #endregion
    #endregion
}

