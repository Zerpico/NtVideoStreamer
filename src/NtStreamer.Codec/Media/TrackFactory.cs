using NtStreamer.Core.Models;

namespace NtStreamer.Codec.Media;

/// <summary>
/// Единая точка создания MediaTrack: используется демуксером, транскодером и генератором,
/// чтобы не дублировать создание треков. Видео-треку передаём parameter sets (Annex-B SPS/PPS/VPS),
/// он парсит их сам; width/height/fps - опциональный fallback для продьюсеров без битстрима.
/// </summary>
public static class TrackFactory
{
    /// <summary>
    /// Если parameterSets не пуст - скармливаем треку (оттуда SPS/PPS/VPS и геометрия);
    /// width/height/fps применяем поверх, если заданы.
    /// </summary>
    public static VideoTrack CreateVideoTrack(
        CodecType codec,
        int index,
        string trackId,
        ReadOnlySpan<byte> parameterSets = default,
        int? width = null,
        int? height = null,
        double? fps = null)
    {
        VideoTrack track = codec switch
        {
            CodecType.H264 => new H264Track { Index = index, TrackId = trackId, TimebaseNum = 1, TimebaseDen = 90000, PacketizationMode = 1 },
            CodecType.HEVC => new H265Track { Index = index, TrackId = trackId, TimebaseNum = 1, TimebaseDen = 90000 },
            CodecType.VVC => new VvcTrack { Index = index, TrackId = trackId, TimebaseNum = 1, TimebaseDen = 90000 },
            CodecType.VP8 => new Vp8Track { Index = index, TrackId = trackId, TimebaseNum = 1, TimebaseDen = 90000 },
            CodecType.VP9 => new Vp9Track { Index = index, TrackId = trackId, TimebaseNum = 1, TimebaseDen = 90000 },
            CodecType.MPEG2VIDEO => new Mpeg2Track { Index = index, TrackId = trackId, TimebaseNum = 1, TimebaseDen = 90000 },
            CodecType.MPEG4 => new Mpeg4Track { Index = index, TrackId = trackId, TimebaseNum = 1, TimebaseDen = 90000 },
            CodecType.MJPEG => new MjpegTrack { Index = index, TrackId = trackId, TimebaseNum = 1, TimebaseDen = 90000 },
            _ => throw new NotSupportedException($"Unsupported video codec: {codec}"),
        };

        if (!parameterSets.IsEmpty)
            track.TryUpdateFromAccessUnit(parameterSets.ToArray(), isKeyFrame: true);

        if (width is not null || height is not null || fps is not null)
            track.SetDimensions(width ?? 0, height ?? 0, fps ?? 0);

        return track;
    }

    /// <summary>
    /// Для AAC: AudioSpecificConfig берём из extradata, иначе синтезируем из частоты и каналов.
    /// bitsPerCodedSample задаёт битрейт G.726 (2..5 бит -> G726-16/24/32/40), иначе игнорируется.
    /// </summary>
    public static AudioTrack CreateAudioTrack(
        CodecType codec,
        int index,
        string trackId,
        int sampleRate,
        int channels,
        ReadOnlySpan<byte> extradata = default,
        int bitsPerCodedSample = 0)
    {
        switch (codec)
        {
            case CodecType.AAC:
                var aac = new AACTrack { Index = index, TrackId = trackId, TimebaseNum = 1, TimebaseDen = sampleRate > 0 ? sampleRate : 90000 };
                var asc = extradata.IsEmpty ? BuildAudioSpecificConfig(sampleRate, channels) : extradata.ToArray();
                aac.Configure(sampleRate, channels, asc);
                return aac;

            case CodecType.MP3:
            case CodecType.MP2:
                var mp3 = new Mp3Track(codec) { Index = index, TrackId = trackId, TimebaseNum = 1, TimebaseDen = sampleRate > 0 ? sampleRate : 44100 };
                mp3.Configure(sampleRate, channels);
                return mp3;

            case CodecType.OPUS:
                var opus = new OpusTrack { Index = index, TrackId = trackId, TimebaseNum = 1, TimebaseDen = 48000 };
                opus.Configure(sampleRate, channels);
                return opus;

            case CodecType.PCM_ALAW:
            case CodecType.PCM_MULAW:
                var pcm = new PcmTrack(codec) { Index = index, TrackId = trackId, TimebaseNum = 1, TimebaseDen = 8000 };
                pcm.Configure(sampleRate > 0 ? sampleRate : 8000, channels > 0 ? channels : 1);
                return pcm;

            case CodecType.ADPCM_G722:
                // 16 kHz audio, but the RTP timestamp clock is 8 kHz (RFC 3551).
                var g722 = new G722Track { Index = index, TrackId = trackId, TimebaseNum = 1, TimebaseDen = G722Track.RtpClockRate };
                g722.Configure(sampleRate > 0 ? sampleRate : 16000, channels > 0 ? channels : 1);
                return g722;

            case CodecType.ADPCM_G726:
            case CodecType.ADPCM_G726LE:
                // bitsPerCodedSample selects the rate; default 4 -> G726-32.
                var g726 = new G726Track(bitsPerCodedSample > 0 ? bitsPerCodedSample : 4, codec == CodecType.ADPCM_G726LE)
                {
                    Index = index, TrackId = trackId, TimebaseNum = 1, TimebaseDen = 8000,
                };
                return g726;

            case CodecType.GSM:
                var gsm = new GsmTrack { Index = index, TrackId = trackId, TimebaseNum = 1, TimebaseDen = 8000 };
                gsm.Configure(sampleRate > 0 ? sampleRate : 8000, channels > 0 ? channels : 1);
                return gsm;

            case CodecType.PCM_S16LE:
            case CodecType.PCM_S16BE:
                var l16 = new L16Track(codec == CodecType.PCM_S16LE)
                {
                    Index = index, TrackId = trackId, TimebaseNum = 1, TimebaseDen = sampleRate > 0 ? sampleRate : 8000,
                };
                l16.Configure(sampleRate > 0 ? sampleRate : 8000, channels > 0 ? channels : 1);
                return l16;

            case CodecType.VORBIS:
                // Vorbis требует реальную extradata (3 setup-заголовка, xiph-laced) -
                // синтезировать её нельзя, в отличие от AAC.
                if (extradata.IsEmpty)
                    throw new NotSupportedException("Vorbis track requires codec extradata (setup headers).");
                var vorbis = new VorbisTrack { Index = index, TrackId = trackId, TimebaseNum = 1, TimebaseDen = sampleRate > 0 ? sampleRate : 48000 };
                vorbis.Configure(sampleRate, channels, extradata.ToArray());
                return vorbis;

            default:
                throw new NotSupportedException($"Unsupported audio codec: {codec}");
        }
    }

    /// <summary>2-байтовый AAC AudioSpecificConfig (LC profile) для заданного формата.</summary>
    private static byte[] BuildAudioSpecificConfig(int sampleRate, int channels)
    {
        var sampleRateIndex = sampleRate switch
        {
            96000 => 0x00,
            88200 => 0x01,
            64000 => 0x02,
            48000 => 0x03,
            44100 => 0x04,
            32000 => 0x05,
            24000 => 0x06,
            22050 => 0x07,
            16000 => 0x08,
            12000 => 0x09,
            11025 => 0x0A,
            8000 => 0x0B,
            7350 => 0x0C,
            _ => 0x03,
        };

        var config = (2 << 11) | (sampleRateIndex << 7) | (channels << 3);
        return [(byte)(config >> 8), (byte)(config & 0xFF)];
    }
}
