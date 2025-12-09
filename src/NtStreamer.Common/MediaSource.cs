using NtStreamer.Common;
using NtStreamer.Common.Buffers;
using NtStreamer.Common.EventLoops;
using NtStreamer.Common.Queue;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.Metrics;
using System.Drawing;
using System.Net.Security;
using System.Net.Sockets;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using FrameRingType = NtStreamer.Common.Queue.DataQue<NtStreamer.Common.Buffers.FrameBuffer>;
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

/// <summary>
/// Класс для хранения ссылки на объект MediaSource с возможностью проверки на существование
/// Эмулирует поведение указателя из C++
/// </summary>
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
        var loop = EventLoop.CurrentLoop;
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
                                loop.Async(() =>
                                    {
                                        GetOrCreateAsync(uri, vhost, protocol, type, callback, createFunc, connKey);
                                    }, true);

                            });
                        }

                        loop.AddTimerTask(waitStreamOnlineTimeMs, () =>
                        {
                            //logInfo << "get a key: " << key;
                            lock (_mtxRegister) ;
                            if (_mapRegisterEvent.ContainsKey(key))
                            {
                                _mapRegisterEvent.Remove(key, out _);
                            }

                            return 0;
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
                            loop.Async(/*[uri, vhost, protocol, type, cb, create, connKey]*/() => {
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
            frameSource.GetLoop().Async(/*[frameSource, src, cb]*/() => 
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
        _loop.Async(/*[frameSource, srcStream, src, cb]*/() => 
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
            _loop.AddTimerTask(nonePlayerWaitTime, /*[wSelf, size]*/() =>
                {
                    if (!wSelf.TryGetTarget(out var self))
                    {
                        return 0;
                    }

                    //logTrace << "onReaderChanged task" << ", path: " << self->_urlParser.path_;
                    if (size == 0 && self._origin)
                    {
                        lock (_mtxTotalSource) ;
                        //logTrace << "onReaderChanged _mtxStreamSource";
                        if (self._mapConnection.Count > 0 || self._mapSink.Count > 0)
                        {
                            return 0;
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
                                return 0;
                            }

                            //logTrace << "onReaderChanged relese" << ", path: " << self->_urlParser.path_;
                            foreach (var source in self._mapSource)
                            {
                                source.Value.DelSink(self);
                            }

                            self._mapSource.Clear();
                        }
                    }

                    return 0;
                },
                (flag, task) =>
                {
                    if (!wSelf.TryGetTarget(out var self))
                    {
                        return;
                    }
                    if (self._task)
                    {
                        self._task->quit = false;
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

            _loop.AddTimerTask(firstTrackWaitTime, () =>
            {
                if (!wSelf.TryGetTarget(out var self))
                {
                    return 0;
                }

                if (self._hasReady)
                {
                    return 0;
                }

                if (self._hasAudio && self._stage500Ms)
                {
                    self._stage500Ms = false;
                    return (ulong)sencondTrackWaitTime;
                }
                else
                {
                    self.OnReady();
                }

                return 0;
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

            _loop.AddTimerTask(firstTrackWaitTime, /*[wSelf]*/() =>
            {
                if (!wSelf.TryGetTarget(out var self))
                {
                    return 0;
                }

                if (self._hasReady)
                {
                    return 0;
                }

                if (self._hasVideo && self._stage500Ms)
                {
                    self._stage500Ms = false;
                    return (ulong)sencondTrackWaitTime;
                }
                else
                {
                    self.OnReady();
                }

                return 0;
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
                    _loop.AddTimerTask(5000, () => 
                    {
                        if (!wSelf.TryGetTarget(out var self))
                        {
                            return 0;
                        }

                        self._bitrate = (float)((self.GetBytes() - self._lastBytes_5s) * 8 / 5.0);
                        self._lastBytes_5s = self.GetBytes();

                        return 5000;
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



public class FrameMediaSource : MediaSource
{
    private TimeClock _frameClock = new();
    private FrameBuffer _frame;
    private FrameBuffer _keyframe;
    private DataQue<FrameBuffer>? _ring;

    private bool _sendConfig = false;
    private int _ring_size = 256;
    private int _gopTime = 0;
    private float _fps = 0;
    private ulong _frameCount = 0;
    private ulong _lastFrameTime = 0;
    private ulong _lastKeyframeTime = 0;
    private StampAdjust _videoStampAdjust;
    private StampAdjust _audioStampAdjust;

    public FrameMediaSource(UrlParser urlParser, EventLoop loop) : base(urlParser, loop)
    {
        _frameClock.Start();
    }

    public override void OnFrame(FrameBuffer frame)
    {
        if (_ring == null)
        {
            //logDebug << "_ring is empty, path: " << _urlParser.path_ << ", this: " << this;
            return;
        }

        if (_origin && !IsReady())
        {
            //logTrace << "add to mediasource onframe";
            base.OnFrame(frame);
            return;
        }

        if (frame == null || !_mapTrackInfo.ContainsKey(frame.TrackIndex))
        {
            return;
        }

        if (!_mapTrackInfo[frame.TrackIndex].IsReady())
        {
            return;
        }

        var now = TimeClock.Now();
        if (_frameClock.StartToNow() > 5000)
        {
            _fps = (float)(_frameCount * 1000.0 / _frameClock.StartToNow());
            _frameCount = 0;
            _frameClock.Update();
        }

        bool keyframe = false;
        if (frame.TrackType == (int)TrackType.Video)
        {
            _lastFrameTime = (ulong)now;
            if (frame.IsNonPicNalu)
                return;

            _mapTrackInfo[frame.TrackIndex].OnFrame(frame);
            if (frame.StartFrame)
            {
                ++_frameCount;
                keyframe = true;
                // _sendConfig = true;

                if (_videoStampAdjust != null)
                    _videoStampAdjust.InputStamp(ref frame.Pts, ref frame.Dts, 1);
                if (_frame != null)
                {
                    _ring.Write(_frame, false);
                    _frame = null;
                }
                _ring.Write(frame, keyframe);
            }
            else if (frame.IsNewNalu && _frame != null)
            {
                if (_frame.KeyFrame)
                {
                    _keyframe = _frame;
                    _gopTime = (int)(now - (long)_lastKeyframeTime);
                    _lastKeyframeTime = (ulong)now;
                    if (_frame.Codec == "h264" || _frame.Codec == "h265" || _frame.Codec == "h266")
                    {
                        if (!_sendConfig)
                        {
                            FrameBuffer vps;
                            FrameBuffer sps;
                            FrameBuffer pps;
                            _mapTrackInfo[_frame.TrackIndex].GetVpsSpsPps(out vps, out sps, out pps);

                            if (vps == null)
                            {
                                keyframe = true;
                            }
                            else
                            {
                                keyframe = false;
                                vps.Dts = _frame.Dts;
                                vps.Pts = _frame.Pts;
                                vps.TrackIndex = _frame.TrackIndex;
                                _ring.Write(vps, true);
                            }

                            sps.Dts = _frame.Dts;
                            sps.Pts = _frame.Pts;
                            sps.TrackIndex = _frame.TrackIndex;
                            _ring.Write(sps, keyframe);

                            pps.Dts = _frame.Dts;
                            pps.Pts = _frame.Pts;
                            pps.TrackIndex = _frame.TrackIndex;
                            _ring.Write(pps, false);
                        }
                    }
                    _sendConfig = false;
                }
                _ring.Write(_frame, false);
                if (_videoStampAdjust != null)
                    _videoStampAdjust.InputStamp(ref frame.Pts, ref frame.Dts, 1);
                _frame = frame;
            }
            else
            {
                if (_frame == null)
                {
                    if (_videoStampAdjust != null)
                        _videoStampAdjust.InputStamp(ref frame.Pts, ref frame.Dts, 1);
                    _frame = frame;
                }
                else
                {
                    _frame._buffer.append(frame._buffer);
                }
            }
        }
        else
        {
            int samples = 0;
            if (frame.Codec == "aac")
            {
                samples = 1024;
            }
            else if (frame.Codec == "g711a" || frame.Codec == "g711u")
            {
                samples = frame.Size - frame.StartSizeValue;
            }
            if (_audioStampAdjust != null)
                _audioStampAdjust.InputStamp(ref frame.Pts, ref frame.Dts, samples);
            _ring.Write(frame, false);
        }
    }

    public override void AddTrack(TrackInfo? track)
    {
        //logTrace << "on add track to sink, uri: " << _urlParser.path_;

        var weakSelf = new FrameMediaSourcePtr(this);
        if (_ring == null)
        {
            _ring = new(_ring_size, size =>
            {
                if (weakSelf.TryGetTarget(out var self))
                {
                    self.OnReaderChanged(size);
                }
            });
        }

        base.AddTrack(track);
        if (track == null)
            return;
        
        if (track.TrackType == "video" && !_origin)
        {
            _videoStampAdjust = new VideoStampAdjust(0);
            if (_originSrc.TryGetTarget(out var originSrc))
            {
                _videoStampAdjust.SetStampMode((StampMode)originSrc.GetVideoStampMode());
            }
        }
        else if (track.TrackType == "audio" && !_origin)
        {
            _audioStampAdjust = new AudioStampAdjust(0);
            _audioStampAdjust.SetCodec(track.Codec);
            if (_originSrc.TryGetTarget(out var originSrc))
            {
                _audioStampAdjust.SetStampMode((StampMode)originSrc.GetAudioStampMode());
            }
        }

        if (track.IsReady())
        {
            foreach (var sink in _mapSink)
            {
                sink.Value.AddTrack(track);
            }
        }
    }

    public override void AddSink(MediaSource sink)
    {
        base.AddSink(sink);

        foreach (var track in _mapTrackInfo)
        {
            if (track.Value == null || !track.Value.IsReady())
            {
                continue;
            }
            //logTrace << "on add track to sink, uri: " << _urlParser.path_;
            sink.AddTrack(track.Value);
        }
        sink.OnReady();

        var weakSelf = new FrameMediaSourcePtr(this);
        if (_ring == null)
        {
            _ring = new(_ring_size, size =>
            {
                if (weakSelf.TryGetTarget(out var self))
                {
                    self.OnReaderChanged(size);
                }
            });
        }
        _ring.AddOnWrite(sink.get(), (inB, is_key) => 
        {
            if (!weakSelf.TryGetTarget(out _))
            {
                return;
            }

            sink.OnFrame(inB);
        });
    }

    public override void DelSink(MediaSource sink)
    {
        base.DelSink(sink);

        _ring.DelOnWrite(sink.get());
        if (_mapSink.Count == 0)
        {
            foreach(var source in _mapSource)
            {
                source.Value.DelSink(this);
            }
            if (_urlParser.Type != "transcode")
            {
                Release();
            }
        }
    }
}



//public static MediaSource Get(this MediaSource source, string uri, string vhost)
//{
//    if (string.IsNullOrEmpty(uri) || string.IsNullOrEmpty(vhost))
//    {
//        return null;
//    }
//   // lock_guard<recursive_mutex> lck(_mtxTotalSource);
//    string key = uri + "_" + vhost;
//    if (source._totalSource.find(key) == _totalSource.end())
//    {
//        return nullptr;
//    }
//    return _totalSource[key];
//}




/*
public abstract class MediaSource : IDisposable
{
    // Статические коллекции для управления всеми источниками
    private static readonly ConcurrentDictionary<MediaSourcePtr, MediaSource> _totalSources = new();
    private static readonly ConcurrentDictionary<MediaSourcePtr, MediaClient> _mapPlayer = new();

    // Статические события для регистрации
    private static readonly ConcurrentDictionary<string, List<Action>> _mapRegisterEvent = new();

    // Объекты синхронизации
    private readonly ReaderWriterLockSlim _streamSourceLock = new();
    private readonly ReaderWriterLockSlim _trackInfoLock = new();
    private readonly ReaderWriterLockSlim _connectionLock = new();
    private readonly ReaderWriterLockSlim _onReadyFuncLock = new();
    private readonly ReaderWriterLockSlim _onDetachFuncLock = new();

    // Коллекции для хранения связей
    private readonly ConcurrentDictionary<MediaSourcePtr, MediaSource> _mapSink = new();
    private readonly ConcurrentDictionary<MediaSourcePtr, MediaSource> _mapSource = new();

    // Коллекции для треков
    private readonly ConcurrentDictionary<int, TrackInfo> _mapTrackInfo = new();
    private readonly ConcurrentDictionary<int, TrackInfo> _mapLockTrackInfo = new();

    // Флаги состояния
    private bool _hasAudio = false;
    private bool _hasVideo = false;
    protected bool _videoReady = false;
    protected bool _audioReady = false;
    private bool _stage500Ms = true;

    // Основные свойства
    protected bool _origin = false;
    protected bool _isPush = true;
    protected long _createTime = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    protected SourceStatus _status = SourceStatus.Waiting;
    protected UrlParser _urlParser;
    protected MediaSource _originSrc;
    protected object _recordReader; // Заглушка, не реализуем функциональность

    // Дополнительные свойства
    private bool _hasReady = false;
    private int _audioStampMode = 0;
    private int _videoStampMode = 0;
    private float _bitrate = 0;
    private long _lastBytes_5s = 0;
    private WeakReference<Socket> _originSocket;
    private Timer _bitrateTimer;
    private readonly List<FrameBuffer> _frameList = new();

    // Коллекции для обратных вызовов
    private readonly ConcurrentDictionary<object, Action> _mapOnReadyFunc = new();
    private readonly ConcurrentDictionary<object, Action> _mapOnDetachFunc = new();
    private readonly ConcurrentDictionary<object, int> _mapConnection = new();

    // Указатель на себя - для эмуляции указателя в C++
    internal readonly MediaSourcePtr _ptr;

    // Кольцевой буфер для фреймов
    protected readonly DataQue<FrameBuffer> _ring;

    /// <summary>
    /// Конструктор
    /// </summary>
    /// <param name="urlParser">Парсер URL</param>
    /// <param name="ringSize">Размер кольцевого буфера</param>
    public MediaSource(UrlParser urlParser, int ringSize = 256)
    {
        _urlParser = urlParser ?? throw new ArgumentNullException(nameof(urlParser));
        _ring = new DataQue<FrameBuffer>(ringSize);

        // Создаем указатель на себя
        _ptr = new MediaSourcePtr(this);

        // Регистрируем себя в глобальной коллекции
        _totalSources[_ptr] = this;

        // Инициализация таймера для обновления битрейта
        _bitrateTimer = new Timer(UpdateBitrate, null, 5000, 5000);
    }

    #region Статические методы

    /// <summary>
    /// Получить или создать источник
    /// </summary>
    public static MediaSource GetOrCreate(string uri, string vhost, string protocol, string type,
        Func<MediaSource> create)
    {
        if (string.IsNullOrEmpty(uri) || string.IsNullOrEmpty(vhost))
            return null;
        
        // Поиск существующего источника
        foreach (var kvp in _totalSources)
        {
            if (kvp.Value._urlParser.Path == uri && kvp.Value._urlParser.Vhost == vhost)
            {
                var source = kvp.Value;
                if (source._status == SourceStatus.Waiting)
                {
                    source._status = SourceStatus.Init;
                }
                else if (source._status >= SourceStatus.Available)
                {
                    return source;
                }

                return source;
            }
        }

        // Создаем новый источник
        var src = create();
        src._status = SourceStatus.Init;
        return src;
    }

    /// <summary>
    /// Асинхронное получение или создание источника
    /// </summary>
    public static async Task GetOrCreateAsync(string uri, string vhost, string protocol, string type,
        Action<MediaSource> callback, Func<MediaSource> create, object connKey)
    {
        if (string.IsNullOrEmpty(uri) || string.IsNullOrEmpty(vhost))
        {
            callback?.Invoke(null);
            return;
        }

        // Поиск существующего источника
        MediaSource src = null;
        foreach (var kvp in _totalSources)
        {
            if (kvp.Value._urlParser.Path == uri && kvp.Value._urlParser.Vhost == vhost)
            {
                src = kvp.Value;
                break;
            }
        }

        if (src == null)
        {
            // В реальной реализации здесь была бы логика загрузки из файла,
            // получения от источника или других асинхронных операций
            await Task.Delay(100);
            callback?.Invoke(null);
        }
        else if (src._status >= SourceStatus.Available)
        {
            src.AddConnection(connKey);
            callback?.Invoke(src);
        }
        else
        {
            // Регистрация обратного вызова на событие готовности
            src.AddOnReady(connKey, () => callback?.Invoke(src));
        }
    }

    /// <summary>
    /// Получить источник по URI и виртуальному хосту
    /// </summary>
    public static MediaSource Get(string uri, string vhost)
    {
        if (string.IsNullOrEmpty(uri) || string.IsNullOrEmpty(vhost))
            return null;

        foreach (var kvp in _totalSources)
        {
            if (kvp.Value._urlParser.Path == uri && kvp.Value._urlParser.Vhost == vhost)
            {
                return kvp.Value;
            }
        }

        return null;
    }

    /// <summary>
    /// Получить источник с проверкой протокола и типа
    /// </summary>
    public static MediaSource Get(string uri, string vhost, string protocol, string type)
    {
        var source = Get(uri, vhost);
        if (source != null && source._urlParser.Protocol == protocol && source._urlParser.Type == type)
        {
            return source;
        }

        return source?.GetFromOrigin(protocol, type);
    }

    /// <summary>
    /// Получить все источники
    /// </summary>
    public static IReadOnlyDictionary<MediaSourcePtr, MediaSource> GetAllSources() =>
        new Dictionary<MediaSourcePtr, MediaSource>(_totalSources);

    /// <summary>
    /// Удалить источник
    /// </summary>
    public static void Release(string uri, string vhost)
    {
        foreach (var kvp in _totalSources)
        {
            if (kvp.Value._urlParser.Path == uri && kvp.Value._urlParser.Vhost == vhost)
            {
                _totalSources.TryRemove(kvp.Key, out _);
                break;
            }
        }
    }

    #endregion

    #region Свойства

    /// <summary>
    /// Установить источником
    /// </summary>
    public void SetOrigin() => _origin = true;

    /// <summary>
    /// Установить действие (push/pull)
    /// </summary>
    public void SetAction(bool isPush) => _isPush = isPush;

    /// <summary>
    /// Получить действие
    /// </summary>
    public bool GetAction() => _isPush;

    /// <summary>
    /// Установить источник
    /// </summary>
    public void SetOrigin(MediaSource src) => _originSrc = src;

    /// <summary>
    /// Получить источник
    /// </summary>
    public MediaSource GetOrigin() => _originSrc;

    /// <summary>
    /// Проверить, является ли источником
    /// </summary>
    public bool IsOrigin() => _origin;

    /// <summary>
    /// Установить статус
    /// </summary>
    public void SetStatus(SourceStatus status) => _status = status;

    /// <summary>
    /// Получить статус
    /// </summary>
    public SourceStatus GetStatus() => _status;

    /// <summary>
    /// Получить протокол
    /// </summary>
    public string GetProtocol() => _urlParser.Protocol;

    /// <summary>
    /// Получить тип
    /// </summary>
    public string GetType() => _urlParser.Type;

    /// <summary>
    /// Получить путь
    /// </summary>
    public string GetPath() => _urlParser.Path;

    /// <summary>
    /// Получить виртуальный хост
    /// </summary>
    public string GetVhost() => _urlParser.Vhost;

    /// <summary>
    /// Получить время создания
    /// </summary>
    public long GetCreateTime() => _createTime;

    /// <summary>
    /// Проверить, готов ли источник
    /// </summary>
    public bool IsReady() => _hasReady;

    /// <summary>
    /// Получить битрейт
    /// </summary>
    public float GetBitrate() => _bitrate;

    /// <summary>
    /// Установить режим временных меток для аудио
    /// </summary>
    public void SetAudioStampMode(int mode) => _audioStampMode = mode;

    /// <summary>
    /// Получить режим временных меток для аудио
    /// </summary>
    public int GetAudioStampMode() => _audioStampMode;

    /// <summary>
    /// Установить режим временных меток для видео
    /// </summary>
    public void SetVideoStampMode(int mode) => _videoStampMode = mode;

    /// <summary>
    /// Получить режим временных меток для видео
    /// </summary>
    public int GetVideoStampMode() => _videoStampMode;

    /// <summary>
    /// Получить количество подключений
    /// </summary>
    public int ConnectionCount => _mapConnection.Count;

    /// <summary>
    /// Получить количество синков
    /// </summary>
    public int SinkCount => _mapSink.Count;

    /// <summary>
    /// Получить количество источников
    /// </summary>
    public int SourceCount => _mapSource.Count;

    #endregion

    #region Методы управления соединениями

    /// <summary>
    /// Добавить подключение
    /// </summary>
    public void AddConnection(object key)
    {
        _mapConnection[key] = 1;
    }

    /// <summary>
    /// Удалить подключение
    /// </summary>
    public void DelConnection(object key)
    {
        _mapConnection.TryRemove(key, out _);
    }

    #endregion

    #region Методы управления обратными вызовами

    /// <summary>
    /// Добавить обратный вызов на готовность
    /// </summary>
    public void AddOnReady(object key, Action onReady)
    {
        if (_status == SourceStatus.Available)
        {
            onReady?.Invoke();
        }
        else
        {
            _mapOnReadyFunc[key] = onReady;
        }
    }

    /// <summary>
    /// Удалить обратный вызов на готовность
    /// </summary>
    public void DelOnReady(object key)
    {
        _mapOnReadyFunc.TryRemove(key, out _);
    }

    /// <summary>
    /// Добавить обратный вызов на отключение
    /// </summary>
    public void AddOnDetach(object key, Action onDetach)
    {
        _mapOnDetachFunc[key] = onDetach;
    }

    /// <summary>
    /// Удалить обратный вызов на отключение
    /// </summary>
    public void DelOnDetach(object key)
    {
        _mapOnDetachFunc.TryRemove(key, out _);
    }

    #endregion

    #region Методы управления связями

    /// <summary>
    /// Добавить синк
    /// </summary>
    public virtual void AddSink(MediaSource src)
    {
        if (src != null && !ReferenceEquals(this, src))
        {
            _mapSink[src._ptr] = src;
        }
    }

    /// <summary>
    /// Удалить синк
    /// </summary>
    public virtual void DelSink(MediaSource src)
    {
        if (src != null)
        {
            _mapSink.TryRemove(src._ptr, out _);
        }
    }

    /// <summary>
    /// Добавить источник
    /// </summary>
    public virtual void AddSource(MediaSource src)
    {
        if (src != null && !ReferenceEquals(this, src))
        {
            _mapSource[src._ptr] = src;
        }
    }

    /// <summary>
    /// Удалить источник
    /// </summary>
    public virtual void DelSource(MediaSource src)
    {
        if (src != null)
        {
            _mapSource.TryRemove(src._ptr, out _);
        }
    }

    /// <summary>
    /// Получить все синки
    /// </summary>
    public IEnumerable<MediaSource> GetSinks() => _mapSink.Values;

    /// <summary>
    /// Получить все источники
    /// </summary>
    public IEnumerable<MediaSource> GetSources() => _mapSource.Values;

    #endregion

    #region Методы работы с треками

    /// <summary>
    /// Добавить трек
    /// </summary>
    public virtual void AddTrack(TrackInfo? track)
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
        else
        {
            return;
        }

        _mapTrackInfo[track.Index] = track;
        track.SetUrlParser(_urlParser);

        _trackInfoLock.EnterWriteLock();
        try
        {
            _mapLockTrackInfo[track.Index] = track;
        }
        finally
        {
            _trackInfoLock.ExitWriteLock();
        }
    }

    /// <summary>
    /// Получить информацию о треках
    /// </summary>
    public virtual IReadOnlyDictionary<int, TrackInfo> GetTrackInfo()
    {
        _trackInfoLock.EnterReadLock();
        try
        {
            return new Dictionary<int, TrackInfo>(_mapLockTrackInfo);
        }
        finally
        {
            _trackInfoLock.ExitReadLock();
        }
    }

    #endregion

    #region Основные методы

    /// <summary>
    /// Обработка фрейма
    /// </summary>
    public virtual async Task OnFrameAsync(FrameBuffer frame)
    {
        if (frame == null) return;

        if (_hasReady && _hasAudio && _hasVideo)
        {
            // Если источник уже готов и есть оба типа данных, просто передаем фрейм
            await ForwardFrameAsync(frame);
            return;
        }

        // Сохраняем фрейм для последующей обработки, если источник еще не готов
        if (!_hasReady)
        {
            lock (_frameList)
            {
                // Ограничиваем размер очереди
                if (_frameList.Count >= 100)
                {
                    _frameList.RemoveAt(0);
                }
                _frameList.Add(frame);
            }
        }

        // Обработка по типу фрейма
        if (frame.TrackType == (int)TrackType.Video)
        {
            if (_videoReady)
            {
                await ForwardFrameAsync(frame);
                return;
            }

            _hasVideo = true;

            if (_mapTrackInfo.TryGetValue(frame.TrackIndex, out var track))
            {
                track.OnFrame(frame);
                if (track.IsReady())
                {
                    _videoReady = true;
                    await ScheduleReadyCheckAsync();
                }
            }
        }
        else if (frame.TrackType == (int)TrackType.Audio)
        {
            if (_audioReady)
            {
                await ForwardFrameAsync(frame);
                return;
            }

            if (_mapTrackInfo.TryGetValue(frame.TrackIndex, out var track))
            {
                track.OnFrame(frame);
                if (track.IsReady())
                {
                    _audioReady = true;
                    await ScheduleReadyCheckAsync();
                }
            }
        }

        // Проверка готовности
        if (_audioReady && _videoReady && !_hasReady)
        {
            OnReady();
        }
        else
        {
            await ForwardFrameAsync(frame);
        }
    }

    /// <summary>
    /// Пересылка фрейма синкам
    /// </summary>
    protected virtual async Task ForwardFrameAsync(FrameBuffer frame)
    {
        var tasks = _mapSink.Values
            .Where(sink => sink != null)
            .Select(sink => sink.OnFrameAsync(frame))
            .ToArray();

        if (tasks.Length > 0)
        {
            await Task.WhenAll(tasks);
        }
    }

    /// <summary>
    /// Запланировать проверку готовности
    /// </summary>
    private async Task ScheduleReadyCheckAsync()
    {
        await Task.Delay(500);

        if (_hasReady) return;

        if (_hasAudio && _hasVideo && _stage500Ms)
        {
            _stage500Ms = false;
            await Task.Delay(5000);
        }

        OnReady();
    }

    /// <summary>
    /// Обработчик готовности источника
    /// </summary>
    public virtual void OnReady()
    {
        if (_hasReady) return;

        _hasReady = true;

        // Сохраняем обратные вызовы перед их вызовом
        Action[] onReadyFuncs;
        _onReadyFuncLock.EnterReadLock();
        try
        {
            onReadyFuncs = _mapOnReadyFunc.Values.ToArray();
        }
        finally
        {
            _onReadyFuncLock.ExitReadLock();
        }

        // Вызов всех зарегистрированных обратных вызовов
        foreach (var func in onReadyFuncs)
        {
            try
            {
                func?.Invoke();
            }
            catch (Exception ex)
            {
                // Логирование ошибки
                System.Diagnostics.Debug.WriteLine($"Error in OnReady callback: {ex.Message}");
            }
        }

        // Очистка коллекции после вызова
        _mapOnReadyFunc.Clear();

        // Уведомление синков о готовности
        foreach (var sink in _mapSink.Values.Where(s => s != null))
        {
            try
            {
                sink.OnReady();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error notifying sink of ready state: {ex.Message}");
            }
        }

        // Обработка накопленных фреймов
        ProcessQueuedFrames();
    }

    /// <summary>
    /// Обработка накопленных фреймов
    /// </summary>
    private void ProcessQueuedFrames()
    {
        if (_frameList.Count == 0) return;

        FrameBuffer[] framesToProcess;
        lock (_frameList)
        {
            framesToProcess = _frameList.ToArray();
            _frameList.Clear();
        }

        // Асинхронная обработка фреймов
        _ = Task.Run(async () =>
        {
            foreach (var frame in framesToProcess)
            {
                await OnFrameAsync(frame);
            }
        });
    }

    /// <summary>
    /// Количество плееров
    /// </summary>
    public virtual int PlayerCount() => 0;

    /// <summary>
    /// Общее количество плееров (включая синки)
    /// </summary>
    public virtual int TotalPlayerCount()
    {
        var count = PlayerCount();

        // Рекурсивно добавляем количество плееров из синков
        foreach (var sink in _mapSink.Values.Where(s => s != null))
        {
            count += sink.TotalPlayerCount();
        }

        return count;
    }

    /// <summary>
    /// Получить количество байт
    /// </summary>
    public virtual long GetBytes() => 0;

    /// <summary>
    /// Получить список клиентов
    /// </summary>
    public virtual void GetClientList(Action<IReadOnlyList<ClientInfo>> func)
    {
        func?.Invoke(new List<ClientInfo>());
    }

    /// <summary>
    /// Установить сокет источника
    /// </summary>
    public virtual void SetOriginSocket(Socket socket) =>
        _originSocket = socket != null ? new WeakReference<Socket>(socket) : null;

    /// <summary>
    /// Получить сокет источника
    /// </summary>
    public virtual Socket GetOriginSocket()
    {
        if (_originSocket?.TryGetTarget(out var socket) == true)
        {
            return socket;
        }
        return null;
    }

    /// <summary>
    /// Получить кольцевой буфер
    /// </summary>
    public DataQue<FrameBuffer> GetRing() => _ring;

    #endregion

    #region Вспомогательные методы

    /// <summary>
    /// Освободить ресурсы
    /// </summary>
    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Защищенный метод освобождения ресурсов
    /// </summary>
    protected virtual void Dispose(bool disposing)
    {
        if (disposing)
        {
            // Удаляем себя из глобальной коллекции
            _totalSources.TryRemove(_ptr, out _);

            // Освобождаем таймер
            _bitrateTimer?.Dispose();
            _bitrateTimer = null;

            // Освобождаем объекты синхронизации
            _streamSourceLock?.Dispose();
            _trackInfoLock?.Dispose();
            _connectionLock?.Dispose();
            _onReadyFuncLock?.Dispose();
            _onDetachFuncLock?.Dispose();
        }
    }

    /// <summary>
    /// Деструктор
    /// </summary>
    ~MediaSource()
    {
        Dispose(false);
    }

    /// <summary>
    /// Получить источник от оригинала
    /// </summary>
    protected virtual MediaSource GetFromOrigin(string protocol, string type)
    {
        if (!_origin && _originSrc != null)
        {
            var originTrack = _originSrc.GetTrackInfo()
                .FirstOrDefault(t => t.Value.TrackType == "video" || t.Value.TrackType == "audio");

            if (originTrack.Value != null)
            {
                return _originSrc;
            }
        }
        else if (_origin)
        {
            // В реальности здесь должна быть логика получения источника по протоколу и типу
            return null;
        }

        return null;
    }

    /// <summary>
    /// Обновление битрейта
    /// </summary>
    private void UpdateBitrate(object state)
    {
        var currentBytes = GetBytes();
        _bitrate = (currentBytes - _lastBytes_5s) * 8 / 5.0f;
        _lastBytes_5s = currentBytes;
    }

    /// <summary>
    /// Освободить источник
    /// </summary>
    public virtual void Release()
    {
        if (_origin)
        {
            // Удаление из глобальной коллекции
            _totalSources.TryRemove(_ptr, out _);

            // Очистка внутренних коллекций
            _streamSourceLock.EnterWriteLock();
            try
            {
                // Уведомление всех синков об отключении
                var sinks = _mapSink.Values.ToArray();
                _mapSink.Clear();

                foreach (var sink in sinks.Where(s => s != null))
                {
                    try
                    {
                        sink.Release();
                    }
                    catch {  }
                }
            }
            finally
            {
                _streamSourceLock.ExitWriteLock();
            }
        }
        else
        {
            // Удаление из источника
            _originSrc?.DelSink(this);
            _mapSource.Clear();
        }

        // Вызов обратных вызовов отключения
        Action[] detachFuncs;
        _onDetachFuncLock.EnterReadLock();
        try
        {
            detachFuncs = _mapOnDetachFunc.Values.ToArray();
        }
        finally
        {
            _onDetachFuncLock.ExitReadLock();
        }

        foreach (var func in detachFuncs)
        {
            try
            {
                func?.Invoke();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error in OnDetach callback: {ex.Message}");
            }
        }

        _mapOnDetachFunc.Clear();
    }

    #endregion
}

/// <summary>
/// Источник медиа на основе фреймов
/// </summary>
public class FrameMediaSource : MediaSource
{
    private bool _sendConfig = false;
    private int _gopTime = 0;
    private float _fps = 0;
    private long _frameCount = 0;
    private long _lastFrameTime = 0;
    private long _lastKeyframeTime = 0;
    private readonly object _frameLock = new object();
    private FrameBuffer _keyframe;
    private FrameBuffer _frame;

    // Хранение последних временных меток по типу трека
    private readonly Dictionary<TrackType, long> _lastTimestamps = new();

    // Адаптеры временных меток для синхронизации
    private readonly Dictionary<TrackType, StampAdjust> _stampAdjusters = new();

    /// <summary>
    /// Конструктор
    /// </summary>
    public FrameMediaSource(UrlParser urlParser, int ringSize = 256)
        : base(urlParser, ringSize)
    {
        _stampAdjusters[TrackType.Video] = new StampAdjust();
        _stampAdjusters[TrackType.Audio] = new StampAdjust();
        _lastTimestamps[TrackType.Video] = 0;
        _lastTimestamps[TrackType.Audio] = 0;
    }

    /// <summary>
    /// Добавить трек
    /// </summary>
    public override void AddTrack(TrackInfo? track)
    {
        base.AddTrack(track);

        // Сбрасываем флаги готовности при добавлении нового трека
        if (track?.TrackType == "video")
        {
            _videoReady = false;
        }
        else if (track?.TrackType == "audio")
        {
            _audioReady = false;
        }
    }

    /// <summary>
    /// Добавить синк
    /// </summary>
    public override void AddSink(MediaSource src)
    {
        base.AddSink(src);

        // При добавлении синка, отправляем ему все накопленные данные
        if (IsReady() && _keyframe != null)
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    // Отправляем ключевой кадр
                    await src.OnFrameAsync(_keyframe);

                    // Отправляем кэш фреймов из кольцевого буфера
                    var cache = GetRing().GetCache();
                    foreach (var frame in cache)
                    {
                        await src.OnFrameAsync(frame);
                    }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Error sending cached frames to sink: {ex.Message}");
                }
            });
        }
    }

    /// <summary>
    /// Обработка фрейма
    /// </summary>
    public override async Task OnFrameAsync(FrameBuffer.Ptr frame)
    {
        if (frame == null) return;

        // Адаптация временных меток для корректной синхронизации
        frame = AdjustTimestamp(frame);

        // Обновление информации о GOP
        UpdateGopInfo(frame);

        // Сохранение ключевого кадра
        if (IsKeyFrame(frame))
        {
            lock (_frameLock)
            {
                _keyframe = frame;
                _lastKeyframeTime = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            }
        }

        // Запись во внутренний кольцевой буфер
        try
        {
            await GetRing().WriteAsync(frame, IsKeyFrame(frame));
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Error writing to ring buffer: {ex.Message}");
        }

        // Вызов базовой логики (обработка, пересылка синкам и т.д.)
        await base.OnFrameAsync(frame);
    }

    /// <summary>
    /// Ввод нового фрейма в источник
    /// </summary>
    public async Task InputFrameAsync(FrameBuffer.Ptr frame)
    {
        await OnFrameAsync(frame);
    }

    /// <summary>
    /// Получить текущее значение FPS
    /// </summary>
    public float GetFps() => _fps;

    /// <summary>
    /// Получить время (в мс) с момента последнего фрейма
    /// </summary>
    public long GetLastFrameTime() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - _lastFrameTime;

    /// <summary>
    /// Получить длительность последнего GOP (в мс)
    /// </summary>
    public int GetLastGopTime() => _gopTime;

    /// <summary>
    /// Получить время (в мс) с последнего ключевого кадра
    /// </summary>
    public long GetLastKeyframeTime() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - _lastKeyframeTime;

    /// <summary>
    /// Получить последний ключевой кадр
    /// </summary>
    public FrameBuffer.Ptr GetKeyframe()
    {
        lock (_frameLock)
        {
            return _keyframe;
        }
    }

    /// <summary>
    /// Обновление информации о GOP
    /// </summary>
    private void UpdateGopInfo(FrameBuffer.Ptr frame)
    {
        var currentTime = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        // Обновляем длительность GOP при получении ключевого кадра
        if (IsKeyFrame(frame))
        {
            _gopTime = (int)(currentTime - _lastFrameTime);
            _lastFrameTime = currentTime;
        }

        // Обновляем FPS
        _frameCount++;
        var elapsed = currentTime - GetCreateTime();
        if (elapsed > 0)
        {
            _fps = _frameCount * 1000.0f / elapsed;
        }
    }

    /// <summary>
    /// Проверка, является ли фрейм ключевым (IDR, SPS, PPS)
    /// </summary>
    private bool IsKeyFrame(FrameBuffer.Ptr frame)
    {
        if (frame == null) return false;

        return frame.GetNalType() == 5 || // IDR
               frame.GetNalType() == 7 || // SPS
               frame.GetNalType() == 8;   // PPS
    }

    /// <summary>
    /// Адаптация временной метки для корректного отображения
    /// </summary>
    private FrameBuffer.Ptr AdjustTimestamp(FrameBuffer.Ptr frame)
    {
        if (frame == null) return frame;

        var trackType = frame.GetTrackType();
        if (!_stampAdjusters.TryGetValue(trackType, out var adjuster))
        {
            return frame;
        }

        // Клонируем фрейм, чтобы не изменять оригинал
        var adjustedFrame = frame.Value.Clone();
        adjustedFrame.TimeStamp = adjuster.Adjust(adjustedFrame.TimeStamp);

        return new FrameBuffer.Ptr(adjustedFrame);
    }

    /// <summary>
    /// Адаптер временных меток для коррекции переполнений и сбросов
    /// Эмулирует поведение из C++: коррекция временных меток при wraparound
    /// </summary>
    private class StampAdjust
    {
        private long _lastStamp = 0;
        private long _adjust = 0;
        private const long ClockRate = 90000; // Стандартная частота для видео (90 кГц)

        /// <summary>
        /// Адаптировать временную метку
        /// </summary>
        public long Adjust(long stamp)
        {
            if (_lastStamp == 0)
            {
                _lastStamp = stamp;
                return 0;
            }

            var diff = stamp - _lastStamp;

            // Если разница отрицательна или очень большая — вероятно, был wraparound
            if (diff < 0 || diff > ClockRate / 2)
            {
                _adjust += ClockRate;
            }
            else if (diff < -ClockRate / 2)
            {
                _adjust -= ClockRate;
            }

            _lastStamp = stamp;
            return stamp + _adjust;
        }
    }
}
*/