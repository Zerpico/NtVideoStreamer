using NtStreamer.Core.Models;

namespace Mse.Tests.TestDoubles;

/// <summary>
/// Минимальный double <see cref="VideoTrack"/>, отдаёт заранее собранные SPS/PPS как
/// <see cref="ParameterSets"/> - именно это MseMuxerSubscriber передаёт в H264Track из
/// SharpMP4 при создании, без живых пакетов.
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
