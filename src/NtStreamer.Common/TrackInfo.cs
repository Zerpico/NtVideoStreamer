using NtStreamer.Common.Buffers;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace NtStreamer.Common;

public enum PayloadType
{
    G711U = 0,
    G723 = 4,
    G711A = 8,
    G722 = 9,
    Mp3 = 14,
    G729 = 18,
    SVACA = 20,
    ADPCMA = 22,
    JPEG = 26,
    MP2T = 33,
    AV1X = 35,
    AAC = 97,
    H26X = 96,
    OPUS = 103,
    VP8 = 105,
    VP9 = 106,
    AV1 = 107,
    H266 = 108,
};

public enum TrackType: int
{
    Video = 0,
    Audio,
    Data,
    Subtitle,
    Invalid
};

public class H264Track : TrackInfo
{
    public override string GetSdp()
    {
        throw new NotImplementedException();
    }

    public override string GetConfig()
    {
        throw new NotImplementedException();
    }

    public override void SetConfig(string config)
    {
        throw new NotImplementedException();
    }

    public override void GetWidthAndHeight(out int width, out int height, out int fps)
    {
        throw new NotImplementedException();
    }

    public override bool IsBFrame(byte[] data, int size)
    {
        throw new NotImplementedException();
    }

    public override void GetVpsSpsPps(out FrameBuffer vps, out FrameBuffer sps, out FrameBuffer pps)
    {
        throw new NotImplementedException();
    }

    public override void SetVps(FrameBuffer vps)
    {
        throw new NotImplementedException();
    }

    public override void SetSps(FrameBuffer sps)
    {
        throw new NotImplementedException();
    }

    public override void SetPps(FrameBuffer pps)
    {
        throw new NotImplementedException();
    }
}

public abstract class TrackInfo
{
    public delegate TrackInfo FuncCreateTrackInfo(int trackType, int payloadType, int samplerate);
    public static Dictionary<string, FuncCreateTrackInfo> MapCreateTrack = new Dictionary<string, FuncCreateTrackInfo>();
    private bool _hasReady = false;    

    // Публичные поля 
    public virtual int PayloadType { get; }
    public virtual int Samplerate { get; }
    public virtual int Timebase { get; } = 0;
    public virtual int Channel { get; }
    public virtual int Index { get; }
    public virtual int Ssrc { get; }
    public virtual int BitPerSample { get; } = 16;
    public virtual int Bitrate { get; } = 0;
    public virtual int Width { get; } = 0;
    public virtual int Height { get; } = 0;
    public virtual int Fps { get; } = 0;
    public virtual byte DependentSliceSegmentsEnabledFlag { get; } = 0;
    public virtual byte NumExtraSliceHeaderBits { get; } = 0;
    public virtual uint PicSizeInCtbsY { get; } = 0;
    public virtual ulong Duration { get; } = 0;
    public virtual string TrackType { get; } = string.Empty;
    public virtual string Codec { get; } = string.Empty;
    public virtual UrlParser Parser { get; protected set; } = new UrlParser("tcp://127.0.0.1");

    // Абстрактные методы
    public abstract string GetSdp();
    public abstract string GetConfig();
    public abstract void SetConfig(string config);
    public abstract void GetWidthAndHeight(out int width, out int height, out int fps);
    public abstract bool IsBFrame(byte[] data, int size);
    public abstract void GetVpsSpsPps(out FrameBuffer vps, out FrameBuffer sps, out FrameBuffer pps);
    public abstract void SetVps(FrameBuffer vps);
    public abstract void SetSps(FrameBuffer sps);
    public abstract void SetPps(FrameBuffer pps);
    
    public virtual bool IsReady() => _hasReady;

    public virtual void OnFrame(FrameBuffer frame)
    {
        _hasReady = true;
    }

    public void SetUrlParser(UrlParser parser)
    {
        Parser = parser;
    }
    
    public static TrackInfo? CreateTrackInfo(string codecName)
    {
        if (MapCreateTrack.TryGetValue(codecName, out var creator))
        {
            return creator(0, 0, 0);
        }
        else
        {
            Console.WriteLine($"invalid codec name: {codecName}");
        }
        return null;
    }

    public static void RegisterTrackInfo(string codecName, FuncCreateTrackInfo func)
    {
        MapCreateTrack[codecName] = func;
    }
}