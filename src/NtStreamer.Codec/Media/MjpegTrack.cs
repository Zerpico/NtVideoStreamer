using System.Text;
using NtStreamer.Codec.Bitstream;
using NtStreamer.Core.Models;

namespace NtStreamer.Codec.Media;

/// <summary>
/// MJPEG video track.
/// Парсит JPEG access unit и хранит текущий кадр для RTP-пакетизатора.
/// </summary>
public sealed class MjpegTrack : VideoTrack
{
    private MjpegFrameInfo? _currentFrame;

    public MjpegTrack()
    {
        TimebaseNum = 1;
        TimebaseDen = 90000;
    }

    public override CodecType CodecType => CodecType.MJPEG;

    public override string SdpCodecName => "JPEG";

    public override int? StaticPayloadType => 26;

    /// <summary>
    /// Для MJPEG нет отдельного codec config как SPS/PPS.
    /// SDP можно строить даже до первого кадра.
    /// </summary>
    public override bool IsConfigReady => true;

    /// <summary>
    /// Последний распарсенный JPEG-кадр.
    /// </summary>
    public MjpegFrameInfo? CurrentFrame => Volatile.Read(ref _currentFrame);

    public override bool TryUpdateFromAccessUnit(ReadOnlyMemory<byte> accessUnit, bool isKeyFrame = false)
    {
        if (accessUnit.IsEmpty)
            return false;

        if (!MjpegFrameParser.TryParse(accessUnit.Span, out var parsed) || parsed is null)
            return false;

        return UpdateCurrent(parsed);
    }

    /// <summary>
    /// Метод для пакетизатора: распарсить текущий access unit и получить полный кадр.
    /// </summary>
    public bool TryGetFrameInfo(ReadOnlyMemory<byte> accessUnit, out MjpegFrameInfo? frameInfo)
    {
        frameInfo = null;

        if (accessUnit.IsEmpty)
            return false;

        if (!MjpegFrameParser.TryParse(accessUnit.Span, out var parsed) || parsed is null)
            return false;

        UpdateCurrent(parsed);
        frameInfo = parsed;
        return true;
    }

    private bool UpdateCurrent(MjpegFrameInfo info)
    {
        var previous = Volatile.Read(ref _currentFrame);

        bool configChanged = previous is null || !info.HasSameCodecConfig(previous);

        // Важно: обновляем даже если конфигурация не изменилась,
        // потому что ScanOffset/ScanDataLength могут отличаться у разных кадров.
        Volatile.Write(ref _currentFrame, info);

        if (configChanged)
        {
            Width = info.PixelWidth;
            Height = info.PixelHeight;
            RaiseChanged();
        }

        return configChanged;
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
}
