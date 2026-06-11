using System;
using System.Text;
using System.Threading;
using NtStreamer.Core.Media;

namespace NtStreamer.Codec.Media;

/// <summary>
/// H.265 (HEVC). Заготовка — структура аналогична H.264, но добавляется VPS.
/// </summary>
public sealed class H265Track : VideoTrack
{
    public override CodecType CodecType => CodecType.H265;
    public override string SdpCodecName => "H265";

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
        if (vps != null && !SpanEquals(_vps, vps)) { Volatile.Write(ref _vps, (byte[])vps.Clone()); changed = true; }
        if (sps != null && !SpanEquals(_sps, sps)) { Volatile.Write(ref _sps, (byte[])sps.Clone()); changed = true; }
        if (pps != null && !SpanEquals(_pps, pps)) { Volatile.Write(ref _pps, (byte[])pps.Clone()); changed = true; }
        if (changed) RaiseChanged();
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
            if (data == null) return;
            sb.Append(first ? " " : ";"); first = false;
            sb.Append(name).Append('=').Append(Convert.ToBase64String(data));
        }
        AppendSprop("sprop-vps", Vps);
        AppendSprop("sprop-sps", Sps);
        AppendSprop("sprop-pps", Pps);
        sb.Append("\r\n");

        sb.Append("a=control:").Append(TrackId).Append("\r\n");
        return sb.ToString();
    }

    private static bool SpanEquals(byte[]? a, byte[] b)
    {
        if (a == null) return false;
        return ((ReadOnlySpan<byte>)a).SequenceEqual(b);
    }
}
