using System.Text;
using NtStreamer.Codec.Bitstream;
using NtStreamer.Core.Models;

namespace NtStreamer.Codec.Media;

/// <summary>
/// H.264 (AVC). Хранит SPS/PPS (raw, без emulation-prevention зачисток), profile-level-id
/// и packetization-mode. Умеет inband обновление SPS/PPS
/// </summary>
public sealed class H264Track : VideoTrack
{
    public override CodecType CodecType => CodecType.H264;
    public override string SdpCodecName => "H264";

    public override IReadOnlyList<byte[]> ParameterSets
    {
        get
        {
            var list = new List<byte[]>(2);
            if (Sps is { } sps)
                list.Add(sps);
            if (Pps is { } pps)
                list.Add(pps);
            return list;
        }
    }

    // Хранение SPS/PPS под volatile-ссылками: писатель - продьюсер, читателей много (адаптеры).
    private byte[]? _sps;
    private byte[]? _pps;

    public int PacketizationMode { get; init; } = 1;

    /// <summary> Последний известный SPS </summary>
    public byte[]? Sps => Volatile.Read(ref _sps);

    /// <summary> Последний известный PPS </summary>
    public byte[]? Pps => Volatile.Read(ref _pps);

    /// <summary> profile-level-id для fmtp в SDP </summary>
    public int? ProfileLevelId { get; private set; }

    public override bool IsConfigReady => Sps != null && Pps != null;

    /// <summary> Прямая установка SPS/PPS (если продьюсер уже распарсил avcC контейнера) </summary>
    public void SetParameterSets(byte[]? sps, byte[]? pps)
    {
        bool changed = false;
        if (sps != null && !ByteArraysEqual(_sps, sps))
        {
            Volatile.Write(ref _sps, (byte[])sps.Clone());
            UpdateResolutionFromSps(sps);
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

    /// <summary>
    /// Inband обновление: вытащить SPS/PPS NALU из access unit (Annex-B или AVCC).
    /// Разбор делегируется NalUnitReader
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
            if (nalu.IsEmpty)
                continue;
            int naluType = nalu[0] & 0x1F;
            // 7 = SPS, 8 = PPS
            if (naluType == 7)
            {
                if (!ByteArraysEqual(_sps, nalu))
                {
                    Volatile.Write(ref _sps, nalu.ToArray());
                    UpdateResolutionFromSps(nalu);
                    changed = true;
                }
            }
            else if (naluType == 8)
            {
                if (!ByteArraysEqual(_pps, nalu))
                {
                    Volatile.Write(ref _pps, nalu.ToArray());
                    changed = true;
                }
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
        //sb.Append("c=IN IP4 0.0.0.0\r\n");
        sb.Append("a=rtpmap:").Append(rtpPayloadType).Append(' ').Append(SdpCodecName)
          .Append('/').Append(TimebaseDen).Append("\r\n");

        sb.Append("a=fmtp:").Append(rtpPayloadType)
          .Append(" packetization-mode=").Append(PacketizationMode);

        var profile = ProfileLevelId;
        if (profile > 0)
            sb.Append(";profile-level-id=").Append(string.Format("{0:X6}", profile));

        var sps = Sps;
        var pps = Pps;
        if (sps != null && pps != null)
        {
            sb.Append(";sprop-parameter-sets=")
              .Append(Convert.ToBase64String(sps)).Append(',')
              .Append(Convert.ToBase64String(pps));
        }
        sb.Append("\r\n");

        sb.Append("a=control:").Append(TrackId).Append("\r\n");
        return sb.ToString();
    }

    private void UpdateResolutionFromSps(ReadOnlySpan<byte> sps)
    {
        // SPS приходит из внешнего потока: обрезанный/битый кадр не должен выбрасывать
        try
        {
            if (!H264NalParser.H264DecodeSps(sps, out int profileIdc,
                    out int width, out int height, out double fps))
                return;

            if (width > 0)
                Width = width;
            if (height > 0)
                Height = height;
            if (fps > 0)
                FrameRate = fps;

            ProfileLevelId = profileIdc;
        }
        catch (Exception)
        {
            // Оставляем последние валидные размеры/частоту.
        }
    }

    private static bool ByteArraysEqual(byte[]? a, ReadOnlySpan<byte> b)
    {
        if (a == null)
            return false;
        return ((ReadOnlySpan<byte>)a).SequenceEqual(b);
    }
}

