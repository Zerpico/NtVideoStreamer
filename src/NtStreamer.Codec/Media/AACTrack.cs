using System.Globalization;
using System.Text;
using NtStreamer.Core.Models;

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
    /// Таблица частот дискретизации по sampling_frequency_index (ISO/IEC 14496-3).
    /// </summary>
    private static readonly int[] SamplingFrequencies =
    {
        96000, 88200, 64000, 48000, 44100, 32000, 24000, 22050,
        16000, 12000, 11025, 8000, 7350, 0, 0, 0
    };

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

    /// <summary>
    /// Inband-обновление для источников, отдающих AAC в ADTS-обёртке (RTSP/RTMP/live):
    /// из ADTS-заголовка восстанавливаем AudioSpecificConfig, частоту и число каналов.
    ///
    /// В mp4 access-unit'ы — «сырой» AAC без ADTS, поэтому здесь обычно ничего не
    /// происходит (конфиг приходит из контейнера через <see cref="Configure"/>).
    /// </summary>
    public override bool TryUpdateFromAccessUnit(ReadOnlyMemory<byte> accessUnit, bool isKeyFrame = false)
    {
        var span = accessUnit.Span;
        // Заголовок ADTS — минимум 7 байт. Syncword: 0xFFF (12 бит), layer == 00.
        if (span.Length < 7)
            return false;
        if (span[0] != 0xFF || (span[1] & 0xF6) != 0xF0)
            return false;

        // profile (audioObjectType-1): 2 бита; sampling_frequency_index: 4 бита;
        // channel_configuration: 3 бита (1 бит в [2], 2 бита в [3]).
        int profile = (span[2] >> 6) & 0x03;
        int freqIndex = (span[2] >> 2) & 0x0F;
        int channelConfig = ((span[2] & 0x01) << 2) | ((span[3] >> 6) & 0x03);

        if (freqIndex >= SamplingFrequencies.Length || SamplingFrequencies[freqIndex] == 0)
            return false;
        if (channelConfig == 0)
            return false;

        int audioObjectType = profile + 1;

        // AudioSpecificConfig (2 байта): AOT(5) | freqIdx(4) | chanCfg(4) | GASpecificConfig(3 нуля).
        byte ascByte0 = (byte)((audioObjectType << 3) | ((freqIndex >> 1) & 0x07));
        byte ascByte1 = (byte)(((freqIndex & 0x01) << 7) | ((channelConfig & 0x0F) << 3));
        var asc = new[] { ascByte0, ascByte1 };

        // Configure поднимет Changed только если ASC реально изменился.
        Configure(SamplingFrequencies[freqIndex], channelConfig, asc);
        return true;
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
            foreach (var b in asc)
                sb.Append(b.ToString("X2", CultureInfo.InvariantCulture));
        }
        sb.Append("\r\n");

        sb.Append("a=control:").Append(TrackId).Append("\r\n");
        return sb.ToString();
    }
}

