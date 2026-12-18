using System.Globalization;
using System.Text;

namespace NtStreamer.Delivery.Hls;

public sealed record HlsVariantManifestInfo(
    string Id,
    long Bandwidth,
    int Width,
    int Height,
    double FrameRate,
    string Codecs,
    string MediaPlaylistUri);

public sealed record HlsMediaSegmentInfo(long Number, double DurationSeconds);

/// <summary>Построение HLS master playlist (multivariant).</summary>
public static class HlsMasterPlaylistBuilder
{
    public static byte[] Build(IReadOnlyList<HlsVariantManifestInfo> variants)
    {
        ArgumentNullException.ThrowIfNull(variants);
        if (variants.Count == 0)
            throw new ArgumentException("At least one variant is required.", nameof(variants));

        var sb = new StringBuilder(256);
        sb.Append("#EXTM3U\n");
        sb.Append("#EXT-X-VERSION:7\n");
        sb.Append("#EXT-X-INDEPENDENT-SEGMENTS\n");
        foreach (var variant in variants)
        {
            sb.Append("#EXT-X-STREAM-INF:BANDWIDTH=")
                .Append(Math.Max(1L, variant.Bandwidth).ToString(CultureInfo.InvariantCulture));
            if (variant.Width > 0 && variant.Height > 0)
            {
                sb.Append(",RESOLUTION=")
                    .Append(variant.Width.ToString(CultureInfo.InvariantCulture))
                    .Append('x')
                    .Append(variant.Height.ToString(CultureInfo.InvariantCulture));
            }
            if (variant.FrameRate > 0)
            {
                sb.Append(",FRAME-RATE=")
                    .Append(variant.FrameRate.ToString("0.###", CultureInfo.InvariantCulture));
            }
            if (!string.IsNullOrWhiteSpace(variant.Codecs))
            {
                sb.Append(",CODECS=\"")
                    .Append(variant.Codecs)
                    .Append('"');
            }
            sb.Append('\n')
                .Append(variant.MediaPlaylistUri)
                .Append('\n');
        }
        return Encoding.UTF8.GetBytes(sb.ToString());
    }
}

/// <summary>Построение live media playlist для muxed fMP4-варианта.</summary>
public static class HlsMediaPlaylistBuilder
{
    public static byte[] Build(
        string presentationId,
        IReadOnlyList<HlsMediaSegmentInfo> segments,
        long mediaSequence,
        int targetDurationSeconds,
        int discontinuitySequence)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(presentationId);
        ArgumentNullException.ThrowIfNull(segments);
        if (segments.Count == 0)
            throw new ArgumentException("At least one segment is required.", nameof(segments));

        var target = Math.Max(1, targetDurationSeconds);
        var sb = new StringBuilder(512);
        sb.Append("#EXTM3U\n");
        sb.Append("#EXT-X-VERSION:7\n");
        sb.Append("#EXT-X-TARGETDURATION:").Append(target.ToString(CultureInfo.InvariantCulture)).Append('\n');
        sb.Append("#EXT-X-MEDIA-SEQUENCE:").Append(Math.Max(0, mediaSequence).ToString(CultureInfo.InvariantCulture)).Append('\n');
        if (discontinuitySequence > 0)
        {
            sb.Append("#EXT-X-DISCONTINUITY-SEQUENCE:")
                .Append(discontinuitySequence.ToString(CultureInfo.InvariantCulture))
                .Append('\n');
        }
        sb.Append("#EXT-X-INDEPENDENT-SEGMENTS\n");
        sb.Append("#EXT-X-MAP:URI=\"init/").Append(presentationId).Append("\"\n");
        foreach (var segment in segments)
        {
            sb.Append("#EXTINF:")
                .Append(Math.Max(0, segment.DurationSeconds).ToString("0.000", CultureInfo.InvariantCulture))
                .Append(",\n");
            sb.Append("segments/").Append(presentationId).Append('/')
                .Append(segment.Number.ToString(CultureInfo.InvariantCulture))
                .Append(".m4s\n");
        }
        return Encoding.UTF8.GetBytes(sb.ToString());
    }
}
