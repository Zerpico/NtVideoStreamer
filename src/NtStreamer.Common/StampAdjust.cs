using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading.Tasks;

namespace NtStreamer.Common;


public enum StampMode
{
    SourceStamp,
    SystemTime,
    Samplerate
};

public abstract class StampAdjust
{
    public abstract void InputStamp(ref long pts, ref long dts, int samples);
    public abstract void SetCodec(string codec);
    public abstract void SetStampMode(StampMode mode);
}

public class AudioStampAdjust : StampAdjust
{
    private StampMode _stampMode = StampMode.SourceStamp;
    private readonly int _samplerate = 0;
    private long _count = 0;
    private long _lastPts;
    private long _avgStep = 0;
    private long _totalStamp = 0;
    private long _startTime = 0;
    private long _totalSysTime;
     
    private long _adjustPts;
    private string _codec;

    public AudioStampAdjust(int samplerate = 8000)
    {
        _samplerate = samplerate;
    }

    public override void InputStamp(ref long pts, ref long dts, int samples)
    {
        if (_startTime == 0)
        {
            _startTime = TimeClock.Now();
            _lastPts = pts;

            pts = 0;
            dts = pts > dts ? (pts - dts) : 0;

            _adjustPts = 0;

            return;
        }

        long step = pts - _lastPts;
        // TODO: 从配置里读
        // logInfo << "audio step: " << step;
        if (step < -500 || step > 500 || step == 0)
        {
            if (_samplerate != 0)
            {
                step = (long)(samples * 1.0 / _samplerate) * 1000;
            }
            else
            {
                step = _avgStep;
            }
            step = 1;
        }

        if (_stampMode == StampMode.Samplerate && (_codec == "g711a" || _codec == "g711u") && samples > 8)
        {
            // Изначально записано как 8000 / 1000, фактическое значение _samplerate / 1000 необходимо использовать позже.
            // Значение, отличное от 0, указывает на то, что временная метка не является кратной (учитывайте потерю пакетов), временная метка требует корректировки.
            if (step % (samples / 8) != 0)
            {
                step = samples / 8;
            }
        }

        _totalSysTime = TimeClock.Now() - _startTime;
        _totalStamp += step;
        ++_count;
        _avgStep = _totalStamp / _count;

        if (_stampMode == StampMode.SystemTime)
        {
            _adjustPts += _totalSysTime / _count;
        }
        else
        {
            _adjustPts += step;
        }
        _lastPts = pts;
        if (pts > dts && pts - dts < 10000)
        {
            dts = _adjustPts + pts - dts;
        }
        else
        {
            dts = (_adjustPts > (dts - pts)) ? (_adjustPts - (dts - pts)) : 0;
        }
        pts = _adjustPts;
    }

    public override void SetCodec(string codec)
    {
        _codec = codec;
    }

    public override void SetStampMode(StampMode mode)
    {
        _stampMode = mode;
    }
};

public class VideoStampAdjust : StampAdjust
{
    private StampMode _stampMode = StampMode.SourceStamp;
    private int _fps;
    private int _guessFps = 25;
    private long _count = 0;
    private long _lastDts;
    private long _avgStep = 0;
    private long _totalStamp = 0;
    private long _startTime = 0;
    private long _totalSysTime;
    private long _adjustDts;

    public VideoStampAdjust(int fps = 0)
    {
        _fps = fps;
    }

    public override void InputStamp(ref long pts, ref long dts, int samples)
    {
        if (_startTime == 0)
        {
            _startTime = TimeClock.Now();
            _lastDts = dts;

            dts = 0;
            pts = dts > pts ? (dts - pts) : 0;

            _adjustDts = 0;

            return;
        }

        // Рассчитайте FPS для каждых 100 пакетов.
        if (_count > 0 && _count % 100 == 0)
        {
            // FPS в SPS может быть вдвое больше фактического FPS.
            var avgFps = (_count * 1000.0 / _totalSysTime);
            if (_fps > 30 && _fps / avgFps == 2.0)
            {
                _guessFps = _fps / 2;
            }
            else if (_fps > 0)
            {
                _guessFps = _fps;
            }
            else
            {
                _guessFps = (int)avgFps;
            }
        }

        // шаг между текущим кадром и предыдущим кадром
        var step = dts - _lastDts;
        if ((step < -500 || step > 500 || step == 0) && _guessFps != 0)
        {
            // step = (samples * 1.0 / _guessFps) * 1000;
            step = 1;
        }

        // Прошедшее системное время
        _totalSysTime = TimeClock.Now() - _startTime;
        // Длительность расчёта PTS
        _totalStamp += step;
        ++_count;
        _avgStep = _totalStamp / _count;

        if (_stampMode == StampMode.SystemTime)
        {
            _adjustDts += _totalSysTime / _count;
        }
        else
        {
            _adjustDts += step;
        }

        _lastDts = dts;
        if (dts > pts && dts - dts < 10000)
        {
            pts = _adjustDts + dts - pts;
        }
        else
        {
            pts = (_adjustDts > (pts - dts)) ? (_adjustDts + (pts - dts)) : 0;
        }
        dts = _adjustDts;
    }

    public override void SetCodec(string codec)
    {
        throw new NotImplementedException();
    }

    public override void SetStampMode(StampMode mode)
    {
        _stampMode = mode;
    }
}