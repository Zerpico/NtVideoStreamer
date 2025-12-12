using NtStreamer.Common.Buffers;
using NtStreamer.Common.EventLoops;
using NtStreamer.Common.Queue;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using OnDetachFunc = System.Action;
using OnReadyFunc = System.Action;

namespace NtStreamer.Common;

public enum SourceStatus
{
    Waiting = 0,
    Init,
    Available,
    Uninit
}

/// <summary> Класс для хранения ссылки на объект MediaSource с возможностью проверки на существование </summary>
public abstract class WPtr<Ptr> : IEquatable<Ptr> 
    where Ptr : class
{
    private readonly WeakReference<Ptr> _weakRef;
    private readonly int _hashCode;
    public WPtr(Ptr source)
    {
        _weakRef = new WeakReference<Ptr>(source ?? throw new ArgumentNullException(nameof(source)));
        _hashCode = RuntimeHelpers.GetHashCode(source);
    }

    public bool TryGetTarget(out Ptr target)
    {
        return _weakRef.TryGetTarget(out target);
    }

    public override bool Equals(object? obj)
    {
        if (obj is null) return false;
        if (ReferenceEquals(this, obj)) return true;
        if (obj.GetType() != GetType()) return false;
        return Equals((WPtr<Ptr>)obj);
    }

    public bool Equals(WPtr<Ptr>? other)
    {
        if (other is null) return false;
        if (ReferenceEquals(this, other)) return true;
        if (_hashCode != other._hashCode) return false;

        if (TryGetTarget(out var thisTarget) && other.TryGetTarget(out var otherTarget))
        {
            return ReferenceEquals(thisTarget, otherTarget);
        }

        return false;
    }

    public bool Equals(Ptr? other)
    {
        if (other is null) return false;
        if (ReferenceEquals(this, other)) return true;
        var otherHashCode = RuntimeHelpers.GetHashCode(other);
        if (_hashCode != otherHashCode) return false;

        if (TryGetTarget(out var thisTarget))
        {
            return ReferenceEquals(thisTarget, other);
        }

        return false;
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(_weakRef, _hashCode);
    }

    public static bool operator ==(WPtr<Ptr>? left, WPtr<Ptr>? right)
    {
        if (left is null) return right is null;
        if (right is null) return false;
        return left.Equals(right);
    }

    public static bool operator !=(WPtr<Ptr> left, WPtr<Ptr> right) => !(left == right);
}

public class MediaSourcePtr : WPtr<MediaSource>
{
    public MediaSourcePtr(MediaSource source) : base(source)
    {
    }
}

public class FrameMediaSourcePtr : MediaSourcePtr
{
    public FrameMediaSourcePtr(MediaSource source) : base(source)
    {
    }
}

public class MediaClientPtr : WPtr<MediaClient>
{
    public MediaClientPtr(MediaClient source) : base(source)
    {
    }
}
// using FrameRingDataType = std::shared_ptr<list<FrameBuffer::Ptr> >;


public abstract class MediaSource
{
    private EventLoop _loop;
    protected bool _origin = false;
    private bool _isPush = true;
    private long _createTime = 0;
    private SourceStatus _status = SourceStatus.Waiting;
    protected UrlParser _urlParser;
    protected WeakReference<MediaSource> _originSrc;
    private ConcurrentDictionary<string/*protocol*/ , Dictionary<string/*type*/ , WeakReference<MediaSource>>> _streamSource;
    private int _sinkSize = 0;
    protected ConcurrentDictionary<MediaSourcePtr, MediaSource> _mapSink;
    protected ConcurrentDictionary<MediaSourcePtr, MediaSource> _mapSource;
    protected Dictionary<int, TrackInfo> _mapTrackInfo;

    private object _mtxStreamSource = new();
    private static object _mtxTotalSource = new();
    private static object _mtxRegister = new();
    private static ConcurrentDictionary<string/*uri*/ , MediaSource> _totalSource;
    private static Dictionary<MediaClientPtr, MediaClient> _mapPlayer;
    private static ConcurrentDictionary<string/*uri_vhost_protocol_type*/ , List<OnReadyFunc>> _mapRegisterEvent;

    private object _trackInfoLck = new();
    private Dictionary<int, TrackInfo> _mapLockTrackInfo;

    protected bool _hasAudio = false;
    protected bool _hasVideo = false;
    protected bool _videoReady = false;
    protected bool _audioReady = false;
    protected bool _stage500Ms = true;

    private bool _hasReady = false;
    private int _audioStampMode = 0; //useSourceStamp;
    private int _videoStampMode = 0;

    private object _mtxOnReadyFunc = new();
    private Dictionary<object, OnReadyFunc> _mapOnReadyFunc;

    private object _mtxOnDetachFunc = new();
    private Dictionary<object, OnDetachFunc> _mapOnDetachFunc;

    private List<FrameBuffer> _frameList = new();


    private float _bitrate = 0;
    private ulong _lastBytes_5s = 0;

    private object _mtxConnection = new();
    private Dictionary<object, int> _mapConnection = new();
    private ITimerTask? _task;

    public MediaSource(UrlParser urlParser, EventLoop loop)
    {
        _urlParser = urlParser;
        _createTime = TimeClock.Now();
        _loop = loop;
    }


    public static MediaSource? Get(string uri, string vhost)
    {
        if (string.IsNullOrEmpty(uri) || string.IsNullOrEmpty(vhost))
            return null;
        
        string key = uri + "_" + vhost;
        return _totalSource.GetValueOrDefault(key);
    }

    public static MediaSource? Get(string uri, string vhost, string protocol, string type)
    {
        if (string.IsNullOrEmpty(uri) || string.IsNullOrEmpty(vhost))
            return null;
        
        MediaSource? source;
        {
            string key = uri + "_" + vhost;
            _totalSource.TryGetValue(key, out source);
        }
        if (source != null && protocol == source.GetUrlProtocol() && type == source.GetUrlType()) 
            return source;

        return source?.GetFromOrigin(protocol, type);
    }

    public static ConcurrentDictionary<string/*uri*/ , MediaSource> GetAllSource()
    {
        lock (_mtxTotalSource)
        {
            return _totalSource;
        }
    }

    public static MediaSource? GetOrCreate(string uri, string vhost, string protocol, string type, Func<MediaSource>? createFunc)
    {
        if (string.IsNullOrEmpty(uri) || string.IsNullOrEmpty(vhost))
            return null;


        lock (_mtxTotalSource)
        {
            string key = uri + "_" + vhost;
            //logDebug << "create source, key: " << key;
            if (_totalSource.TryGetValue(key, out var src) && src.GetStatus() == SourceStatus.Waiting)
            {
                src.SetStatus(SourceStatus.Init);
                //src->setLoop(EventLoop::getCurrentLoop());
            }
            else if (createFunc != null)
            {
                src = createFunc();
                //logTrace << "create a source: " << src.get();
                src.SetStatus(SourceStatus.Init);
            }
            else
            {
                return null;
            }

            return src;
        }
    }

    public MediaSource? GetOrCreate(string protocol, string type, Func<MediaSource>? createFunc)
    {
        lock (_mtxTotalSource)
        {
            var src = _streamSource[protocol][type];
            if (src.TryGetTarget(out var target))
            {
                //logInfo << "another same source is exist";
                return target;
            }

            if (createFunc == null) return null;

            var source = createFunc();
            src.SetTarget(source);
            return source;
        }
    }

    public static void GetOrCreateAsync(string uri, string vhost, string protocol, string type,
        Action<MediaSource?> callback, Func<MediaSource>? createFunc, object connKey)
    {
        if (string.IsNullOrEmpty(uri) || string.IsNullOrEmpty(vhost))
        {
            callback(null);
            return;
        }

        string key = uri + "_" + vhost;
        var loop = IEventLoop.GetCurrentLoop();
        //logInfo << "getOrCreateAsync find src, key: " << key;

        do
        {
            MediaSource src;
            {
                var waitStreamOnlineTimeMs = 15000;
                lock (_mtxTotalSource)
                {
                    if (!_totalSource.TryGetValue(key, out src))
                    {
                        //logDebug << "source is not ready yet, waitfor a while, uri: " << uri; ;
                        //string key = uri + "_" + vhost;// + "_" + protocol + "_" + type;
                        // logInfo << "get a key: " << key;

                        lock (_mtxRegister)
                        {
                            _mapRegisterEvent[key].Add(() =>
                            {
                                //logDebug << "source is ready, start to play again, uri: " << uri;
                                loop.EnqueueAsync(() =>
                                    {
                                        GetOrCreateAsync(uri, vhost, protocol, type, callback, createFunc, connKey);
                                    }, true);

                            });
                        }

                        loop.AddTimerTaskAsync(TimeSpan.FromMilliseconds(waitStreamOnlineTimeMs), () =>
                        {
                            //logInfo << "get a key: " << key;
                            lock (_mtxRegister) ;
                            if (_mapRegisterEvent.ContainsKey(key))
                            {
                                _mapRegisterEvent.Remove(key, out _);
                            }

                            return TimeSpan.Zero;
                        });
                        return;
                    }

                    //logDebug << "getOrCreateAsync find the src, key: " << key;
                    if (src.GetStatus() == SourceStatus.Available)
                    {
                        if (src.GetUrlProtocol() == protocol && src.GetUrlType() == type)
                        {
                            //logDebug << "getOrCreateAsync src:" << uri << " " << protocol << " " << type;
                            src.AddConnection(connKey);
                            callback(src);
                            return;
                        }
                    }
                    else
                    {
                        //logDebug << "source is not ready, uri: " << uri;
                        src.AddOnReady(connKey, /*[uri, vhost, protocol, type, cb, create, connKey, loop]*/() =>
                        {
                            loop.EnqueueAsync(/*[uri, vhost, protocol, type, cb, create, connKey]*/() => {
                                MediaSource.GetOrCreateAsync(uri, vhost, protocol, type, callback, createFunc, connKey);
                            }, true);
                        });
                        return;
                    }
                }
                //logDebug << "getOrCreateAsync find other src, key: " << key;
                if (src.GetOrCreateAsync(protocol, type, callback, createFunc, connKey))
                {
                    // cb(nullptr);
                    return;
                } return;
                
            }
        } while (false);

        //logInfo << "getOrCreateAsync don't find src";
        callback(null);
    }

    public bool GetOrCreateAsync(string protocol, string type,
        Action<MediaSource> callback, Func<MediaSource> createFunc, object connKey)
    {
        //logTrace << "getOrCreateAsync start, uri: " << _urlParser.path_;
        lock(_mtxStreamSource);
        var wsrc = _streamSource[protocol][type];
        
        if (wsrc.TryGetTarget(out var src) && src.GetStatus() >= SourceStatus.Available)
        {
            callback(src);
            // src->setStatus(SourceStatus::AVAILABLE);
            src.AddConnection(connKey);
            return true;
        }

        if (src != null /*&& src->getStatus() < SourceStatus::AVAILABLE*/)
        {
            src.AddConnection(connKey);
            // src->getLoop()->async([src, cb](){
            //     cb(src);
            // }, true, false);
            src.AddOnReady(connKey, /*[src, cb]*/() => 
            {
                callback(src);
            });
            return true;
        }

        //logTrace << "getOrCreateAsync find frame src, uri: " << _urlParser.path_;
        if (src == null)
        {
            src = createFunc();
            if (src == null)
            {
                callback(null);
                return true;
            }
            wsrc.SetTarget(src);
        }

        src.SetLoop(_loop);
        src.AddConnection(connKey);

        string frameSrcType = type == "transcode" ? type : Define.DEFAULT_TYPE;
        var wframeSource = _streamSource[Define.PROTOCOL_FRAME][frameSrcType];
        if (wframeSource.TryGetTarget(out var frameSource))
        {
            frameSource.GetLoop().EnqueueAsync(/*[frameSource, src, cb]*/() => 
            {
                // src->setLoop(frameSource->getLoop());
                src.AddSource(frameSource);
                src.SetStatus(SourceStatus.Init);
                src.SetOrigin(frameSource.GetOrigin());
                frameSource.AddSink(src);
                callback(src);
            }, true, true);
            return true;
        }
        else if (type == "transcode")
        {
            callback(null);
            return true;
        }

        //logTrace << "getOrCreateAsync find other protocol src, uri: " << _urlParser.path_;
        UrlParser parser = _urlParser;
        parser.Protocol = Define.PROTOCOL_FRAME;
        parser.Type = Define.DEFAULT_TYPE;

        frameSource = new FrameMediaSource(parser, _loop);
        wframeSource.SetTarget(frameSource);

        var srcStream = this;
        _loop.EnqueueAsync(/*[frameSource, srcStream, src, cb]*/() => 
        {
            frameSource.SetOrigin(srcStream);
            src.SetOrigin(srcStream);

            frameSource.SetStatus(SourceStatus.Init);
            src.SetStatus(SourceStatus.Init);

            srcStream.AddSink(frameSource);
            frameSource.AddSink(src);

            frameSource.AddSource(srcStream);
            src.AddSource(frameSource);

            //logTrace << "getOrCreateAsync find other src end： " << src;
            callback(src);
        }, true, true);

        return true;
    }

    public MediaSource? GetFromOrigin(string protocol, string type)
    {
        if (!_origin)
        {
            if (_originSrc.TryGetTarget(out var origin))
            {
                var refSource  = origin._streamSource[protocol][type];
                if (refSource.TryGetTarget(out var target))
                    return target;
            }
        }
        else
        {
            //lock_guard<recursive_mutex> lck(_mtxStreamSource);
            var refSource = _streamSource[protocol][type];
            if (refSource.TryGetTarget(out var target))
                return target;
        }

        return null;
    }

    /// <summary> Получить протокол </summary>
    public string GetUrlProtocol() => _urlParser.Protocol;

    /// <summary> Получить тип </summary>
    public string GetUrlType() => _urlParser.Type;

    /// <summary> Получить статус </summary>
    public SourceStatus GetStatus() => _status;

    /// <summary> Установить статус </summary>
    public void SetStatus(SourceStatus status) => _status = status;

    public EventLoop GetLoop() => _loop;
    
    public void SetLoop(EventLoop loop)
    {
        _loop = loop;
    }

    /// <summary> Установить источником </summary>
    public void SetOrigin() => _origin = true;

    /// <summary> Установить источник </summary>
    public void SetOrigin(MediaSource src) => _originSrc.SetTarget(src);

    public MediaSource? GetOrigin()
    {
        _originSrc.TryGetTarget(out var target);
        return target;
    }

    public bool IsOrigin() => _origin;

    public virtual void SetAudioStampMode(int mode) { _audioStampMode = mode; }
    public virtual int GetAudioStampMode() { return _audioStampMode; }
    public virtual void SetVideoStampMode(int mode) { _videoStampMode = mode; }
    public virtual int GetVideoStampMode() { return _videoStampMode; }

    public static void Release(string uri, string vhost)
    {
        lock (_mtxTotalSource)
        {
            string key = uri + "_" + vhost;
            //logTrace << "delete source: " << key;
            _totalSource.Remove(key, out _);
        }
    }

    public ConcurrentDictionary<string/*protocol*/ , Dictionary<string/*type*/ , WeakReference<MediaSource>>> GetMuxerSource()
    {
        lock (_mtxStreamSource)
        {
            return _streamSource;
        }
    }

    public void Release()
    {
        //logInfo << "delete source: " << _urlParser.path_ + "_" + _urlParser.vhost_ << ", _origin: " << _origin
         //       << ", type: " << _urlParser.type_ << ", protocol: " << _urlParser.protocol_;
        if (_origin)
        {
            MediaSource.Release(_urlParser.Path, _urlParser.Vhost);
            {
                lock (_mtxStreamSource)
                {
                    _streamSource.Clear();
                }
            }
            

            //logDebug << "delete source, _origin: " << _origin;
            foreach (var sink in _mapSink)
            {
                //logTrace << "del sink";
                sink.Value.Release();
            }
            _mapSink.Clear();
        }
        else
        {
            //MediaSource src;

            if (_originSrc.TryGetTarget(out var origin))
            {
                lock (origin._mtxStreamSource)
                {
                    origin._streamSource[_urlParser.Protocol].Remove(_urlParser.Type);
                }
            }

            foreach (var sink in _mapSink)
            {
                //logTrace << "del sink";
                sink.Value.Release();
            }
            _mapSink.Clear();
            _mapSource.Clear();
        }
    }


    // 这几个函数都会切到源所在线程执行，所以不用加锁
    public virtual void AddSink(MediaSource src)
    {
        //logTrace << "MediaSource::addSink";
        _mapSink.TryAdd(new MediaSourcePtr(src), src);
        _sinkSize = _mapSink.Count;
    }

    public virtual void DelSink(MediaSource src)
    {
        //logInfo << "MediaSource::delSink";
        _mapSink.Remove(new(src), out _);
        _sinkSize = _mapSink.Count;
    }

    public virtual void AddSource(MediaSource src)
    {
        _mapSource.TryAdd(new MediaSourcePtr(src), src);
    }

    public virtual void DelSource(MediaSource src)
    {
        _mapSource.Remove(new MediaSourcePtr(src), out _);
    }

    public virtual void AddTrack(TrackInfo? track)
    {
        if (track == null) {
            //logWarn << "track is empty";
            return ;
        }

        if (track.TrackType == "video") {
            _hasVideo = true;
        } else if (track.TrackType == "audio")
        {
            _hasAudio = true;
        }
        else
        {
            //logWarn << "get a invalid track: " << track->trackType_;
            return;
        }

        _mapTrackInfo[track.Index] = track;
        track.SetUrlParser(_urlParser);

        lock (_trackInfoLck)
        {
            _mapLockTrackInfo[track.Index] = track;
        }
    }

    public Dictionary<int, TrackInfo> GetTrackInfo()
    {
        lock (_trackInfoLck)
        {
            return _mapLockTrackInfo;
        }
    }

    public int TotalPlayerCount()
    {
        int totalPlayerCount = PlayerCount();

        var muxerSource = GetMuxerSource();
        foreach (var mIt in muxerSource)
        {
            var tSource = mIt.Value;
            foreach (var tIt in tSource)
            {
                if (!tIt.Value.TryGetTarget(out var mSource))
                {
                    continue;
                }
                totalPlayerCount += mSource.PlayerCount();
            }
        }

        return totalPlayerCount;
    }

    public bool IsReady() => _hasReady;

    public virtual int PlayerCount() =>  0;

    public virtual ulong GetBytes() => 0;

    public virtual void AddOnDetach(object key, OnDetachFunc func)
    {
        lock (_mtxOnDetachFunc)
        {
            _mapOnDetachFunc[key] = func;
        }
    }

    public virtual void DelOnDetach(object key)
    {
        lock (_mtxOnDetachFunc)
        {
            _mapOnDetachFunc.Remove(key);
        }
    }

    public virtual void OnReaderChanged(int size)
    {
        //logDebug << "onReaderChanged: " << size << ", path: " << _urlParser.path_
          //  << ", type: " << _urlParser.type_ << ", protocol: " << _urlParser.protocol_ << ", ready: " << isReady();
        if (!IsReady())
        {
            return;
        }

        if (size != 0)
        {
            return;
        }

        if (!_origin)
        {
            int nonePlayerWaitTime = 5000;

            //logTrace << "nonePlayerWaitTime: " << nonePlayerWaitTime << ", path: " << _urlParser.path_;

            var wSelf = new MediaSourcePtr(this);
            _loop.AddTimerTaskAsync(TimeSpan.FromMilliseconds(nonePlayerWaitTime), /*[wSelf, size]*/() =>
                {
                    if (!wSelf.TryGetTarget(out var self))
                    {
                        return TimeSpan.Zero;
                    }

                    //logTrace << "onReaderChanged task" << ", path: " << self->_urlParser.path_;
                    if (size == 0 && self._origin)
                    {
                        lock (_mtxTotalSource) ;
                        //logTrace << "onReaderChanged _mtxStreamSource";
                        if (self._mapConnection.Count > 0 || self._mapSink.Count > 0)
                        {
                            return TimeSpan.Zero;
                        }

                        //logTrace << "onReaderChanged relese" << ", path: " << self->_urlParser.path_;
                        self.Release();

                    }
                    else if (size == 0 && !self._origin)
                    {
                        var src = MediaSource.Get(self._urlParser.Path, self._urlParser.Vhost);
                        //logTrace << "onReaderChanged get src" << ", path: " << self->_urlParser.path_;
                        if (src != null)
                        {
                            //logTrace << "onReaderChanged _mtxStreamSource" << ", path: " << self->_urlParser.path_;
                            lock (src._mtxStreamSource) ;
                            if (self._mapConnection.Count > 0 || self._mapSink.Count > 0)
                            {
                                return TimeSpan.Zero;
                            }

                            //logTrace << "onReaderChanged relese" << ", path: " << self->_urlParser.path_;
                            foreach (var source in self._mapSource)
                            {
                                source.Value.DelSink(self);
                            }

                            self._mapSource.Clear();
                        }
                    }

                    return TimeSpan.Zero;
                },
                (flag, task) =>
                {
                    if (!wSelf.TryGetTarget(out var self))
                    {
                        return;
                    }
                    if (self._task != null)
                    {
                        self._task.Quit();
                    }

                    self._task = task;
                });
        }
    }

    public virtual void AddOnReady(object key, OnReadyFunc func)
    {
        lock (_mtxStreamSource)
        {
            
            if (_status == SourceStatus.Available)
            {
                func();
                return;
            }
            if (!_mapOnReadyFunc.ContainsKey(key))
            {
                _mapOnReadyFunc[key] = func;
            }
        }
    }

    public virtual void OnFrame(FrameBuffer frame)
    {
        var firstTrackWaitTime = 500;
        var sencondTrackWaitTime = 5000;

        if (_hasReady && _hasAudio && _hasVideo)
        {
            return;
        }

        if (!_hasReady)
        {
            _frameList.Add(frame);
            if (_frameList.Count > 100)
            {
                //TODO: clear buffer frame
                _frameList.Clear();
            }
        }

        //logTrace << "frame type:" << (int)frame->getNalType() << " track type:" << frame->getTrackType();
        var wSelf = new MediaSourcePtr(this);

        if (frame.TrackType == (int)TrackType.Video)
        {
            if (_videoReady)
            {
                return;
            }

            _hasVideo = true;

            if (!_mapTrackInfo.ContainsKey(frame.TrackIndex))
            {
                //logInfo << "video track not found:" << frame->_index;
                return;
            }

            var track = _mapTrackInfo[frame.TrackIndex];
            track.OnFrame(frame);
            if (track.IsReady())
            {
                //logInfo << "video track ready: " << track->codec_;
                _videoReady = true;
            }
            else
            {
                return;
            }

            _loop.AddTimerTaskAsync(TimeSpan.FromMilliseconds(firstTrackWaitTime), () =>
            {
                if (!wSelf.TryGetTarget(out var self))
                {
                    return TimeSpan.Zero;
                }

                if (self._hasReady)
                {
                    return TimeSpan.Zero;
                }

                if (self._hasAudio && self._stage500Ms)
                {
                    self._stage500Ms = false;
                    return TimeSpan.FromMilliseconds(sencondTrackWaitTime);
                }
                else
                {
                    self.OnReady();
                }

                return TimeSpan.Zero;
            }, null);
        }
        else if (frame.TrackType == (int)TrackType.Audio)
        {
            if (_audioReady)
            {
                return;
            }

            if (!_mapTrackInfo.ContainsKey(frame.TrackIndex))
            {
                _hasAudio = true;
                return;
            }

            var track = _mapTrackInfo[frame.TrackIndex];
            track.OnFrame(frame);
            if (track.IsReady())
            {
                //logInfo << "audio track ready: " << track->codec_;
                _audioReady = true;
            }
            else
            {
                return;
            }

            _loop.AddTimerTaskAsync(TimeSpan.FromMilliseconds(firstTrackWaitTime), /*[wSelf]*/() =>
            {
                if (!wSelf.TryGetTarget(out var self))
                {
                    return TimeSpan.Zero;
                }

                if (self._hasReady)
                {
                    return TimeSpan.Zero;
                }

                if (self._hasVideo && self._stage500Ms)
                {
                    self._stage500Ms = false;
                    return TimeSpan.FromMilliseconds(sencondTrackWaitTime);
                }
                else
                {
                    self.OnReady();
                }

                return TimeSpan.Zero;
            }, null);
        }

        //logDebug << "_audioReady: " << _audioReady;
        //logDebug << "_videoReady: " << _videoReady;
        if (_audioReady && _videoReady && !_hasReady)
        {
            OnReady();
        }
    }

    public virtual void OnReady()
    {
        if (_hasReady)
        {
            return;
        }

        _hasReady = true;

        //logInfo << "on ready, path: " << _urlParser.path_ << ", protocol: " << _urlParser.protocol_
        //  << ", type: " << _urlParser.type_;

        foreach (var track in _mapTrackInfo)
        {
            bool ready = track.Value.IsReady();
            string msg = ready ? "ready" : "expire";
            //logInfo << "track type: " << track.second->trackType_ << ", codec: " << track.second->codec_ << "(" << msg << ")";
        }

        var statusInfo = new StreamStatusInfo(IsOrigin(), _urlParser.Protocol, _urlParser.Path, _urlParser.Vhost,
            _urlParser.Type, "on", _isPush ? "push" : "pull", "200");

        string key = _urlParser.Path + "_" + _urlParser.Vhost; // + "_" + _urlParser.protocol_ + "_" + _urlParser.type_;
        //logDebug << "start onready from player: " << key;
        lock (_mtxRegister)
        {
            if (_mapRegisterEvent.TryGetValue(key, out var iter))
            {
                foreach (var func in iter)
                {
                    func();
                }

                _mapRegisterEvent.TryRemove(key, out _);
            }
        }

        lock (_mtxStreamSource)
        {
            _status = SourceStatus.Available;
            var mapOnReadyFunc = _mapOnReadyFunc;
            foreach (var onReadyFunc in mapOnReadyFunc)
            {
                onReadyFunc.Value();
            }
            _mapOnReadyFunc.Clear();

            if (_origin)
            {
                if (_loop != null)
                {
                    var wSelf = new MediaSourcePtr(this);
                    _loop.AddTimerTaskAsync(TimeSpan.FromMilliseconds(5000), () => 
                    {
                        if (!wSelf.TryGetTarget(out var self))
                        {
                            return TimeSpan.Zero;
                        }

                        self._bitrate = (float)((self.GetBytes() - self._lastBytes_5s) * 8 / 5.0);
                        self._lastBytes_5s = self.GetBytes();

                        return TimeSpan.FromMilliseconds(5000);
                    }, null);
                }
            }

            if (_frameList.Count > 0)
            {
                foreach (var frame in _frameList)
                {
                    OnFrame(frame);
                }
                _frameList.Clear();
            }
        }
    }

    public virtual void DelConnection(object key)
    {
       // logTrace << "del key: " << key;
       lock (_mtxConnection)
       {
           _mapConnection.Remove(key);
       }
    }

    public virtual void AddConnection(object key)
    {
       // logTrace << "add key: " << key;
       lock (_mtxConnection)
       {
           _mapConnection[key] = 1;
       }
    }
}