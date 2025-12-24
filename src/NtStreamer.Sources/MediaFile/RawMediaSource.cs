using NtStreamer.Common;
using NtStreamer.Common.Buffers;
using NtStreamer.Common.EventLoops;
using NtStreamer.Common.Queue;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using TimeClock = NtStreamer.Common.TimeClock;

namespace NtStreamer.Sources.MediaFile;
/*
public class FrameMediaSource : MediaSource
{
    private bool _sendConfig = false;
    private int _ring_size = 256;
    private int _gopTime = 0;
    private double _fps = 0;
    private long _frameCount = 0;
    private long _lastFrameTime = 0;
    private long _lastKeyframeTime = 0;
    private TimeClock _frameClock = new TimeClock();
    private DataQue<FrameBuffer> _ring;
    private FrameBuffer _frame;
    private FrameBuffer _keyframe;

    private StampAdjust _videoStampAdjust;
    private StampAdjust _audioStampAdjust;

    public FrameMediaSource(UrlParser urlParser, EventLoop loop = null) : base(urlParser, loop)
    {
        _frameClock.Start();
    }

    public DataQue<FrameBuffer> GetRing() => _ring;
    public double GetFps()  => _fps;
    public long GetLastFrameTime() => TimeClock.Now() - _lastFrameTime;
    public int GetLastGopTime() => _gopTime;
    public long GetLastKeyframeTime() => TimeClock.Now() - _lastKeyframeTime;
    public FrameBuffer GetKeyframe() => _keyframe; 

    public override void OnFrame(FrameBuffer frame)
    {
        //if (!_ring)
        //{
        //    logDebug << "_ring is empty, path: " << _urlParser.path_ << ", this: " << this;
        //    return;
        //}
        if (_origin != null && !IsReady())
        {
            //logTrace << "add to mediasource onframe";
            base.OnFrame(frame);
            return;
        }

        if (frame == null || !MapTrackInfo.ContainsKey(frame.TrackIndex))
        {
            return;
        }

        if (!MapTrackInfo[frame.TrackIndex].IsReady())
        {
            return;
        }

        var now = TimeClock.Now();
        if (_frameClock.StartToNow() > 5000)
        {
            _fps = _frameCount * 1000.0 / _frameClock.StartToNow();
            _frameCount = 0;
            _frameClock.Update();
        }

        bool keyframe = false;
        if (frame.TrackType == (int)TrackType.Video)
        {
            _lastFrameTime = now;
            // ++_frameCount;
            // logInfo << "nal type: " << (int)frame->getNalType() << ", pts: " << frame->pts();
            if (frame.IsNonPicNalu)
                return;

            MapTrackInfo[frame.TrackIndex].OnFrame(frame);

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
                ++_frameCount;
                if (_frame.KeyFrame)
                {
                    _keyframe = _frame;
                    _gopTime = (int)(now - _lastKeyframeTime);
                    _lastKeyframeTime = now;
                    if (_frame.Codec == "h264" || _frame.Codec == "h265" || _frame.Codec == "h266")
                    {
                        if (!_sendConfig)
                        {
                            FrameBuffer vps;
                            FrameBuffer sps;
                            FrameBuffer pps;
                            MapTrackInfo[_frame.TrackIndex].GetVpsSpsPps(out vps, out sps, out pps);

                            if (vps != null)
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

                // logInfo << "ring write: frame pts: " << _frame->_pts << ", frame dts: " << _frame->_dts 
                //     << ", type: " << _frame->_trackType << ", this: " << this;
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
                    //_frame._buffer.append(frame->_buffer);
                }
            }
        }
        // if AudioTrack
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

    public override void AddTrack(TrackInfo track)
    {
        //logTrace << "on add track to sink, uri: " << _urlParser.path_;
        var _weakSelf = new WeakReference<FrameMediaSource>(this);

        if (_ring == null)
        {
            Action<int> lam = (size) =>
            {
                if (_weakSelf.TryGetTarget(out var strongSelf))
                {
                    strongSelf.OnReaderChanged(size);
                }
            };

            _ring = new DataQue<FrameBuffer>(_ring_size, lam);// std::make_shared<FrameRingType>(_ring_size, std::move(lam));
        }

        base.AddTrack(track);
        if (track.TrackType == "video" && !_origin)
        {
            _videoStampAdjust = new VideoStampAdjust(0);
            _originSrc.TryGetTarget(out var mm);
            
            var originSrc = GetOrigin();
            if (originSrc != null)
            {
                _videoStampAdjust.SetStampMode((StampMode)originSrc.GetVideoStampMode());
            }
        }
        else if (track.TrackType == "audio" && !_origin)
        {
            _audioStampAdjust = new AudioStampAdjust(0);
            _audioStampAdjust.SetCodec(track.Codec);
            var originSrc = GetOrigin();
            if (originSrc != null)
            {
                _audioStampAdjust.SetStampMode((StampMode)originSrc.GetAudioStampMode());
            }
        }

        if (track.IsReady())
        {
            
            foreach (var sink in GetSinks())
            {
                //logTrace << "on add track to sink, uri: " << _urlParser.path_;
                //     if (sink.second.lock()) {
                //         sink.second.lock()->addTrack(track);
                //     }
                sink.AddTrack(track);
            }
        }
    }

    public override void AddSink(MediaSource sink)
    {
        base.AddSink(sink);
        foreach (var track in MapTrackInfo)
        {
            if (track.Value == null || !track.Value.IsReady())
            {
                continue;
            }
            //logTrace << "on add track to sink, uri: " << _urlParser.path_;
            sink.AddTrack(track.Value);
        }
        sink.OnReady();

        var _weakSelf = new WeakReference<FrameMediaSource>(this);
        if (_ring == null)
        {

            Action<int> lam = (size) =>
            {
                if (_weakSelf.TryGetTarget(out var strongSelf))
                {
                    strongSelf.OnReaderChanged(size);
                }
            };
            
            _ring = new DataQue<FrameBuffer>(_ring_size, lam);
        }

        _ring.AddOnWrite(sink.Id, (ink, is_key) => {
            if (!_weakSelf.TryGetTarget(out var strongSelf))
            {
                return;
            }
            // logInfo << "frame pts: " << in->_pts << ", frame dts: " << in->_dts << ", type: " << in->_trackType;
            // logInfo << "keyframe: " << is_key << ", size: " << in->size() << ", type: " << (int)in->getNalType();
            // logInfo << "frame source type: " << strong_self->_urlParser.type_;
            sink.OnFrame(ink);
            // for (auto& sinkW: strong_self->_mapSink) {
            //     // auto sink = sinkW.second.lock();
            //     auto sink = sinkW.second;
            //     if (sink) {
            //         // logInfo << "sink->onFrame(in)";
            //         sink->onFrame(in);
            //     }
            // }
        });
    }

    public override void RemoveSink(MediaSource sink)
    {
        base.RemoveSink(sink);
        _ring.DelOnWrite(sink.Id);
        
        if (!GetSinks().Any())
        {
            foreach (var source in GetSources())
            {
                source.RemoveSink(this);
            }
            if (_urlParser.Type != "transcode")
            {
                Release();
            }
        }
    }

    public override int PlayerCount()
    {
        return 0;
    }

    public override ulong GetBytes()
    {
        return 0;
    }

    public override void GetClientList(Action<List<ClientInfo>> callback)
    {
        throw new NotImplementedException();
    }
}
*/