using NtStreamer.Core.Models;

namespace Mse.Tests.TestDoubles;

/// <summary>
/// Minimal <see cref="VideoTrack"/> double exposing hand-crafted SPS/PPS as
/// <see cref="ParameterSets"/> — exactly what <see cref="NtStreamer.Application.Mse.Fmp4MuxerSubscriber"/>
/// feeds into SharpMP4's H264Track at construction time, independent of any live packet.
/// </summary>
internal sealed class FakeH264VideoTrack : VideoTrack
{
    private readonly IReadOnlyList<byte[]> _parameterSets;

    public FakeH264VideoTrack(byte[]? sps, byte[]? pps)
    {
        var list = new List<byte[]>(2);
        if (sps != null) list.Add(sps);
        if (pps != null) list.Add(pps);
        _parameterSets = list;
    }

    public override CodecType CodecType => CodecType.H264;
    public override string SdpCodecName => "H264";
    public override bool IsConfigReady => true;
    public override IReadOnlyList<byte[]> ParameterSets => _parameterSets;
    public override string BuildSdpMediaSection(int rtpPayloadType) => string.Empty;
}
