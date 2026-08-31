using System.Text;
using NtStreamer.Codec.Bitstream;
using NtStreamer.Core.Models;

namespace NtStreamer.Codec.Media;

public sealed class VvcTrack : VideoTrack
{
    public override CodecType CodecType => CodecType.VVC;
    public override string SdpCodecName => "H266";

    public override IReadOnlyList<byte[]> ParameterSets
    {
        get
        {
            var list = new List<byte[]>(3);
            if (Vps is { } vps)
                list.Add(vps);
            if (Sps is { } sps)
                list.Add(sps);
            if (Pps is { } pps)
                list.Add(pps);
            return list;
        }
    }

    private byte[]? _vps;
    private byte[]? _sps;
    private byte[]? _pps;

    public byte[]? Vps => Volatile.Read(ref _vps);
    public byte[]? Sps => Volatile.Read(ref _sps);
    public byte[]? Pps => Volatile.Read(ref _pps);

    public override bool IsConfigReady => Vps != null && Sps != null && Pps != null;

    public void SetParameterSets(byte[]? vps, byte[]? sps, byte[]? pps)
    {
        bool changed = false;
        if (vps != null && !ByteArraysEqual(_vps, vps))
        {
            Volatile.Write(ref _vps, (byte[])vps.Clone());
            changed = true;
        }
        if (sps != null && !ByteArraysEqual(_sps, sps))
        {
            Volatile.Write(ref _sps, (byte[])sps.Clone());
            changed = true;
        }
        if (pps != null && !ByteArraysEqual(_pps, pps))
        {
            Volatile.Write(ref _pps, (byte[])pps.Clone());
            changed = true;
        }
        if (changed)
            RaiseChanged();
    }

    public override bool TryUpdateFromAccessUnit(ReadOnlyMemory<byte> accessUnit, bool isKeyFrame = false)
    {
        if (accessUnit.IsEmpty)
            return false;
        if (IsConfigReady && !isKeyFrame)
            return false;

        var nalus = NalUnitReader.ExtractNalus(accessUnit);

        bool changed = false;
        foreach (var naluMem in nalus)
        {
            var nalu = naluMem.Span;
            if (nalu.Length < 2)
                continue;

            int naluType = (nalu[1] >> 3) & 0x1F;

            if (naluType == 14 && !ByteArraysEqual(_vps, nalu))
            {
                Volatile.Write(ref _vps, nalu.ToArray());
                changed = true;
            }
            else if (naluType == 15 && !ByteArraysEqual(_sps, nalu))
            {
                Volatile.Write(ref _sps, nalu.ToArray());
                changed = true;
            }
            else if (naluType == 16 && !ByteArraysEqual(_pps, nalu))
            {
                Volatile.Write(ref _pps, nalu.ToArray());
                changed = true;
            }
        }

        if (changed)
            RaiseChanged();
        return changed;
    }

    public override string BuildSdpMediaSection(int rtpPayloadType)
    {
        var sb = new StringBuilder();
        sb.Append("m=video 0 RTP/AVP ").Append(rtpPayloadType).Append("\r\n");
        sb.Append("a=rtpmap:").Append(rtpPayloadType).Append(' ').Append(SdpCodecName)
          .Append('/').Append(TimebaseDen).Append("\r\n");
        sb.Append("a=control:").Append(TrackId).Append("\r\n");
        return sb.ToString();
    }

    private static bool ByteArraysEqual(byte[]? a, ReadOnlySpan<byte> b)
    {
        if (a == null)
            return false;
        return ((ReadOnlySpan<byte>)a).SequenceEqual(b);
    }
}
