using NtStreamer.Common.Buffers;
using NtStreamer.Common.EventLoops;
using NtStreamer.Common.Queue;

namespace NtStreamer.Common;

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
    private StampAdjust? _videoStampAdjust;
    private StampAdjust? _audioStampAdjust;

    public FrameMediaSource(UrlParser urlParser, IEventLoop loop) : base(urlParser, loop)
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
            if (frame.IsStartFrame)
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
                if (_frame.IsKeyFrame)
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
                    _frame.AppendData(frame.Data);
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
                samples = frame.Size - frame.StartSize;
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
        _ring ??= new(_ring_size, size =>
        {
            if (weakSelf.TryGetTarget(out var self))
            {
                self.OnReaderChanged(size);
            }
        });
        _ring.AddOnWrite(sink.GetHashCode(), (inB, is_key) =>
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

        _ring?.DelOnWrite(sink.GetHashCode());
        if (_mapSink.Count == 0)
        {
            foreach (var source in _mapSource)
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