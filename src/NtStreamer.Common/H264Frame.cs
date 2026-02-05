using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NtStreamer.Common.Buffers;
using NtStreamer.Common.Codec;

namespace NtStreamer.Common;

public enum H264NalType : int
{
    H264_BP = 1,
    H264_DataPartitionA = 2,
    H264_IDR = 5,
    H264_SEI = 6,
    H264_SPS = 7,
    H264_PPS = 8,
    H264_AUD = 9
};

public enum H264SliceType : int
{
    H264_SliceType_P = 0,
    H264_SliceType_B = 1,
    H264_SliceType_I = 2,
    H264_SliceType_SP = 3,
    H264_SliceType_SI = 4,
    H264_SliceType_P1 = 5,
    H264_SliceType_B1 = 6,
    H264_SliceType_I1 = 7,
    H264_SliceType_SP1 = 8,
    H264_SliceType_SI1 = 9,
};



public class H264Frame : FrameBuffer
{
    public H264Frame()
    {
        Codec = "h264";
    }

    public H264Frame(H264Frame? frame)
    {
        if (frame != null)
        {
            Codec = frame.Codec;
            TrackType = frame.TrackType;
            Pts = frame.Pts;
            Dts = frame.Dts;
            Profile = frame.Profile;
            TrackIndex = frame.TrackIndex;
        }
    }

    public override bool IsKeyFrame 
    {
        get
        {
            var type = GetNalType();
            return (H264NalType)type == H264NalType.H264_IDR;
        }
    }

    public override bool IsMetaFrame
    {
        get
        {
            var type = GetNalType();
            return (H264NalType)type switch
            {
                H264NalType.H264_SPS or H264NalType.H264_PPS => true,
                _ => false,
            };
        }
    }

    public override bool IsStartFrame
    {
        get
        {
            var type = GetNalType();
            if ((H264NalType)type == H264NalType.H264_SPS)
            {
                return true;
            }

            return false;
        }
    }

    public override int GetNalType()
    {
        return Buffer.Data[StartSize] & 0x1F;
    }

    public override bool IsBFrame 
    {
        get
        {
            if (this.Buffer.Size <= 5)
            {
                return false;
            }

            var nalType = (H264NalType)this.GetNalType();
            if (nalType != H264NalType.H264_BP && nalType != H264NalType.H264_IDR &&
                nalType != H264NalType.H264_DataPartitionA)
            {
                return false;
            }

            var data = this.Buffer.Data.Slice(5);
            var len = data.Length;

            var startBit = 0;
            unsafe
            {
                fixed (byte* dataPtr = data)
                {
                    var first_mb_in_slice = H264Nal.Ue((byte*)dataPtr, len, ref startBit);
                    var sliceType = H264Nal.Ue((byte*)dataPtr, len, ref startBit);

                    if ((H264SliceType)sliceType == H264SliceType.H264_SliceType_B1 ||
                        (H264SliceType)sliceType == H264SliceType.H264_SliceType_B)
                    {
                        return true;
                    }
                }
            }

            return false;
        }
    }

    public override bool IsNewNalu
    {
        get
        {
            if (Size < 4)
            {
                return false;
            }

            var nalu = Data.Slice(StartSize);
            var bytes = Size - StartSize;
            H264NalType nal_type;

            if (bytes < 2)
                return false;

            nal_type = (H264NalType)(nalu[0] & 0x1f);

            // 7.4.1.2.3 Order of NAL units and coded pictures and association to access units
            if (H264NalType.H264_AUD == nal_type ||
                H264NalType.H264_SPS == nal_type ||
                H264NalType.H264_PPS == nal_type ||
                H264NalType.H264_SEI == nal_type ||
                (14 <= (int)nal_type && (int)nal_type <= 18))
                return false;

            // 7.4.1.2.4 Detection of the first VCL NAL unit of a primary coded picture
            if (H264NalType.H264_IDR == nal_type || H264NalType.H264_DataPartitionA == nal_type ||
                H264NalType.H264_BP == nal_type)
            {
                // Live555 H264or5VideoStreamParser::parse
                // The high-order bit of the byte after the "nal_unit_header" tells us whether it's
                // the start of a new 'access unit' (and thus the current NAL unit ends an 'access unit'):
                return (nalu[1] & 0x80) > 0 ? true : false; // first_mb_in_slice
            }

            return false;
        }
    }

    public override bool IsNonPicNalu
    {
        get
        {
            var type = (Buffer.Data[StartSize]) & 0x1F;
            switch ((H264NalType)type)
            {
                // case H264NalType::H264_SPS:
                // case H264NalType::H264_PPS:
                case H264NalType.H264_AUD:
                case H264NalType.H264_SEI:
                    return true;
                default: return false;
            }
        }
    }

    public override void Split(Action<FrameBuffer> callback)
    {
        if (callback == null)
        {
            throw new ArgumentNullException("Callback must not be null");
        }

        if (Size < 4)
        {
            callback(this);
            return;
        }

        var data = Buffer.Data;
        var prefix = StartSize;

        unsafe
        {
            fixed (byte* ptr = data)
            {
                var start = ptr;
                var end = ptr + Buffer.Size;
                int nextPrefix = 0;

                while (start + prefix < end)
                {
                    var type = (H264NalType)GetNalType(start[prefix]);
                    if (!(type == H264NalType.H264_SPS || type == H264NalType.H264_PPS
                            || type == H264NalType.H264_SEI || type == H264NalType.H264_AUD))
                    {
                        break;
                    }

                    var next_start = findNextNalu(start + prefix, (int)(end - start - prefix), ref nextPrefix);
                    //var nextStart = FindNextNalu(new ReadOnlySpan<byte>(start + prefix, (int)(end - start - prefix)));// (), end - start - prefix, ref next_prefix);
                    if (next_start != null)
                    {
                        //Найдите следующий кадр
                        H264Frame subFrame = new H264Frame(this);
                        subFrame.StartSize = prefix;
                        subFrame.Buffer.Assign(new ReadOnlySpan<byte>(start, (int)(next_start - start)));

                        // cb(start - prefix, next_start - start + prefix, prefix);
                        callback(subFrame);

                        //Поиск начальной позиции в конце следующего кадра
                        start = next_start;
                        //Запишием длину префикса следующего кадра
                        prefix = nextPrefix;
                    }
                    else
                    {
                        break;
                    }
                }

                if (ptr == start)
                {
                    callback(this);
                    return;
                }

                if (start + prefix == end)
                {
                    return;
                }

                H264Frame subbFrame = new(this);
                subbFrame.StartSize = prefix;
                subbFrame.Buffer.Assign(new ReadOnlySpan<byte>(start, (int)(end - start)));

                callback(subbFrame);
            }
        }
    }

    private static unsafe byte* findNextNalu(byte* p, int bytes, ref int leading)
    {
        int i, zeros;
        for (zeros = i = 0; i<bytes; i++)
        {
            if (0x01 == p[i] && zeros >= 2)
            {
                leading = (zeros + 1) > 4 ? 4 : (zeros + 1); // zeros + 0x01
                return p +i + 1 - leading;
            }

            zeros = 0x00 != p[i]? 0 : (zeros + 1);
        }

        return null;
    }

    static int GetNalType(byte nalByte)
    {
        return nalByte & 0x1F;
    }


    public static H264Frame CreateFrame(int startSize, int index, bool addStart)
    {
        var frame = new H264Frame();

        frame.StartSize = startSize;
        frame.Codec = "h264";
        frame.TrackIndex = index;
        frame.TrackType = 0;//VideoTrackType;

        if (addStart)
        {
            frame.Buffer.Assign([(byte)0, (byte)0, (byte)0, (byte)1]);
            frame.StartSize = 4;
        }

        return frame;
    }

    //public static void RegisterFrame()
    //{
    //    RegisterFrame("h264", CreateFrame);
    //}
}
