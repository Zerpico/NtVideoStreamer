using System.Text;
using NtStreamer.Core.Models;
using NtStreamer.Codec.Bitstream;

namespace NtStreamer.Codec.Media;

/// <summary>
/// H.265 (HEVC). Заготовка — структура аналогична H.264, но добавляется VPS.
/// </summary>
public sealed class H265Track : VideoTrack
{
    public override CodecType CodecType => CodecType.HEVC;
    public override string SdpCodecName => "H265";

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
        if (vps != null && !SpanEquals(_vps, vps))
        { Volatile.Write(ref _vps, (byte[])vps.Clone()); changed = true; }
        if (sps != null && !SpanEquals(_sps, sps))
        { Volatile.Write(ref _sps, (byte[])sps.Clone()); changed = true; }
        if (pps != null && !SpanEquals(_pps, pps))
        { Volatile.Write(ref _pps, (byte[])pps.Clone()); changed = true; }
        if (changed)
            RaiseChanged();
    }

    /// <summary>
    /// Inband-обновление: вытащить VPS/SPS/PPS NALU из access unit (Annex-B или HVCC).
    /// Разбиение на NALU делегируется <see cref="NalUnitReader"/>
    /// (он лишь режет по start-code/длине). Тип NALU в HEVC — это биты (header[0] &gt;&gt; 1) &amp; 0x3F:
    /// 32 = VPS, 33 = SPS, 34 = PPS.
    /// </summary>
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
                continue; // HEVC NAL header — 2 байта

            int nalType = (nalu[0] >> 1) & 0x3F;
            switch (nalType)
            {
                case 32 when !SpanEquals(_vps, nalu): // VPS
                    Volatile.Write(ref _vps, nalu.ToArray());
                    changed = true;
                    break;
                case 33 when !SpanEquals(_sps, nalu): // SPS
                    Volatile.Write(ref _sps, nalu.ToArray());
                    changed = true;
                    break;
                case 34 when !SpanEquals(_pps, nalu): // PPS
                    Volatile.Write(ref _pps, nalu.ToArray());
                    changed = true;
                    break;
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
        sb.Append("c=IN IP4 0.0.0.0\r\n");
        sb.Append("a=rtpmap:").Append(rtpPayloadType).Append(' ').Append(SdpCodecName).Append('/').Append(TimebaseDen).Append("\r\n");

        sb.Append("a=fmtp:").Append(rtpPayloadType);
        bool first = true;
        void AppendSprop(string name, byte[]? data)
        {
            if (data == null)
                return;
            sb.Append(first ? " " : ";");
            first = false;
            sb.Append(name).Append('=').Append(Convert.ToBase64String(data));
        }
        AppendSprop("sprop-vps", Vps);
        AppendSprop("sprop-sps", Sps);
        AppendSprop("sprop-pps", Pps);
        sb.Append("\r\n");

        sb.Append("a=control:").Append(TrackId).Append("\r\n");
        return sb.ToString();
    }

    private static bool SpanEquals(byte[]? a, ReadOnlySpan<byte> b)
    {
        if (a == null)
            return false;
        return ((ReadOnlySpan<byte>)a).SequenceEqual(b);
    }
}

