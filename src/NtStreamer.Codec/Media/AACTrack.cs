using System;
using System.Globalization;
using System.Text;
using System.Threading;
using NtStreamer.Core.Media;

namespace NtStreamer.Codec.Media;

/// <summary>
/// AAC (mpeg4-generic). Хранит AudioSpecificConfig (2 байта обычно).
/// </summary>
public sealed class AACTrack : AudioTrack
{
    public override CodecType CodecType => CodecType.AAC;
    public override string SdpCodecName => "MPEG4-GENERIC";

    private byte[]? _audioSpecificConfig;
    public byte[]? AudioSpecificConfig => Volatile.Read(ref _audioSpecificConfig);

    public override bool IsConfigReady => AudioSpecificConfig != null;

    /// <summary>
    /// Установить параметры (обычно вызывается продьюсером один раз после парсинга adts/контейнера).
    /// </summary>
    public void Configure(int sampleRate, int channels, byte[] audioSpecificConfig)
    {
        SampleRate = sampleRate;
        Channels = channels;

        var current = _audioSpecificConfig;
        if (current == null || !((ReadOnlySpan<byte>)current).SequenceEqual(audioSpecificConfig))
        {
            Volatile.Write(ref _audioSpecificConfig, (byte[])audioSpecificConfig.Clone());
            RaiseChanged();
        }
    }

    public override string BuildSdpMediaSection(int rtpPayloadType)
    {
        var sb = new StringBuilder();
        sb.Append("m=audio 0 RTP/AVP ").Append(rtpPayloadType).Append("\r\n");
        sb.Append("c=IN IP4 0.0.0.0\r\n");
        sb.Append("a=rtpmap:").Append(rtpPayloadType).Append(' ').Append(SdpCodecName)
          .Append('/').Append(SampleRate.ToString(CultureInfo.InvariantCulture))
          .Append('/').Append(Channels.ToString(CultureInfo.InvariantCulture)).Append("\r\n");

        sb.Append("a=fmtp:").Append(rtpPayloadType)
          .Append(" streamtype=5;profile-level-id=1;mode=AAC-hbr;sizelength=13;indexlength=3;indexdeltalength=3");

        var asc = AudioSpecificConfig;
        if (asc != null)
        {
            sb.Append(";config=");
            foreach (var b in asc) sb.Append(b.ToString("X2", CultureInfo.InvariantCulture));
        }
        sb.Append("\r\n");

        sb.Append("a=control:").Append(TrackId).Append("\r\n");
        return sb.ToString();
    }
}
