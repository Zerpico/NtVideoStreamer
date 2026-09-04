using System.Globalization;
using System.Text;
using NtStreamer.Core.Models;

namespace NtStreamer.Codec.Media;

/// <summary>
/// Vorbis-аудио. Хранит codec extradata (xiph-laced конкатенацию трёх setup-заголовков:
/// identification / comment / setup) — она нужна как CodecPrivate для A_VORBIS в WebM.
/// Extradata синтезировать нельзя, поэтому она обязана прийти из демуксера/энкодера.
/// </summary>
public sealed class VorbisTrack : AudioTrack
{
    public override CodecType CodecType => CodecType.VORBIS;
    public override string SdpCodecName => "VORBIS";

    private byte[]? _codecPrivate;

    /// <summary>Xiph-laced blob из трёх заголовков (как в codecpar-&gt;extradata FFmpeg).</summary>
    public byte[]? CodecPrivate => Volatile.Read(ref _codecPrivate);

    public override bool IsConfigReady => CodecPrivate != null;

    /// <summary>
    /// CodecPrivate переносится через ParameterSets — так его забирают муксеры
    /// (WebM-движок читает первый набор как CodecPrivate).
    /// </summary>
    public override IReadOnlyList<byte[]> ParameterSets
    {
        get
        {
            var cp = CodecPrivate;
            return cp is { Length: > 0 } ? new[] { cp } : Array.Empty<byte[]>();
        }
    }

    public void Configure(int sampleRate, int channels, byte[] codecPrivate)
    {
        SampleRate = sampleRate;
        Channels = channels;

        var current = _codecPrivate;
        if (current == null || !((ReadOnlySpan<byte>)current).SequenceEqual(codecPrivate))
        {
            Volatile.Write(ref _codecPrivate, (byte[])codecPrivate.Clone());
            RaiseChanged();
        }
    }

    public override string BuildSdpMediaSection(int rtpPayloadType)
    {
        var sb = new StringBuilder();
        sb.Append("m=audio 0 RTP/AVP ").Append(rtpPayloadType).Append("\r\n");
        sb.Append("a=rtpmap:").Append(rtpPayloadType).Append(' ').Append(SdpCodecName)
          .Append('/').Append(SampleRate.ToString(CultureInfo.InvariantCulture))
          .Append('/').Append(Channels.ToString(CultureInfo.InvariantCulture)).Append("\r\n");
        sb.Append("a=control:").Append(TrackId).Append("\r\n");
        return sb.ToString();
    }
}
