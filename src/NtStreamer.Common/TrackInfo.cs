using NtStreamer.Common.Buffers;
using NtStreamer.Common.Codec;
using System.Text;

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
    private FrameBuffer? _sps;
    private FrameBuffer? _pps;
    private string _avcc = string.Empty;
    public override string GetSdp()
    {
        StringBuilder ss = new StringBuilder();
        ss.AppendLine($"m=video 0 RTP/AVP {PayloadType}");
        // ss << "b=AS:" << bitrate << "\r\n";
        ss.AppendLine($"a=rtpmap:{PayloadType} H264/{Samplerate}");
        ss.Append($"a=fmtp:{PayloadType} packetization-mode=1");

        if (_sps != null && _pps != null && _sps.Size > _sps.StartSize && _pps.Size > _pps.StartSize)
        {
            //char strTemp[100];
            int profileLevelId = 0;
            int length = _sps.Size - _sps.StartSize;
            if (length >= 4)
            { // sanity check
                profileLevelId = ((_sps.Data[1]) << 16) |
                                   ((_sps.Data[2]) << 8) |
                                   ((_sps.Data[3])); // profile_idc|constraint_setN_flag|level_idc
            }


            ss.Append($"; profile-level-id={profileLevelId:D6}");
            ss.Append("; sprop-parameter-sets=");
            ss.Append($"{Convert.ToBase64String(_sps.Data)},{Convert.ToBase64String(_pps.Data)}");
            ss.AppendLine();
        }
        else
        {
            ss.AppendLine();
        }
        ss.AppendLine($"a=control:trackID={Index}");
        return ss.ToString();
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
        if (Width > 0 && Height > 0)
        {
            width = Width;
            height = Height;
            fps = Fps;

            return;
        }
        if (_sps == null || _pps == null)
        {
            width = height = fps = 0;
            return;
        }
        var sps = _sps.Data[_sps.StartSize..];
        var size = _sps.Size - _sps.StartSize;
        if (size <= 0)
        {
            width = height = fps = 0;
            return;
        }

        var spsBuffer = new byte[size];
        unsafe
        {
            fixed (byte* sbsBufferPtr = &spsBuffer[0])
            {
                H264Nal.h264_decode_sps(sbsBufferPtr, size, out width, out height, out fps);
                Width = width;
                Height = height;
                Fps = fps;
            }
        }
    }

    public override void GetVpsSpsPps(out FrameBuffer sps, out FrameBuffer pps, out FrameBuffer? vps)
    {
        sps = _sps;
        pps = _pps;
        vps = null;
    }

    public override void SetVps(FrameBuffer vps)
    {
    }

    public override void SetSps(FrameBuffer sps)
    {
        _sps = sps;
    }

    public override void SetPps(FrameBuffer pps)
    {
        pps.Split(subFrame =>
        {
            if (subFrame.GetNalType() == 8)
            {
                _pps = subFrame;
            }
        });
    }

    public override void OnFrame(FrameBuffer? frame)
    {
        if(_sps != null && _pps != null) 
        {
            _hasReady = true;
        }

        if (frame == null || frame.Size < 5)
        {
            return;
        }
        if (frame.GetNalType() == 7)
        {
            SetSps(frame);
        }
        else if (frame.GetNalType() == 8)
        {
            SetPps(frame);
        }
    }
}

public abstract class TrackInfo
{
    public delegate TrackInfo FuncCreateTrackInfo(int trackType, int payloadType, int samplerate);
    public static Dictionary<string, FuncCreateTrackInfo> MapCreateTrack = new Dictionary<string, FuncCreateTrackInfo>();
    protected bool _hasReady = false;    

    // Публичные поля 
    public virtual int PayloadType { get; }
    public virtual int Samplerate { get; }
    public virtual int Timebase { get; } = 0;
    public virtual int Channel { get; }
    public virtual int Index { get; }
    public virtual int Ssrc { get; }
    public virtual int BitPerSample { get; } = 16;
    public virtual int Bitrate { get; } = 0;
    public virtual int Width { get; protected set; } = 0;
    public virtual int Height { get; protected set; } = 0;
    public virtual int Fps { get; protected set; } = 0;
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
    public virtual bool IsBFrame(byte[] data, int size) => false;
    public abstract void GetVpsSpsPps(out FrameBuffer sps, out FrameBuffer pps, out FrameBuffer? vps);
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