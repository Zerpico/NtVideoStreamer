using NtStreamer.Core.Models;

namespace NtStreamer.Delivery.Hls;

internal sealed record HlsVariantInput(
    string Id,
    bool HasVideo,
    string Codecs,
    int Width,
    int Height,
    double FrameRate,
    long Bandwidth,
    HlsSegment Init,
    IReadOnlyList<HlsSegment> Segments,
    int DiscontinuitySequence);

public sealed class HlsVariantSnapshot
{
    public string Id { get; }
    public bool HasVideo { get; }
    public string ContentType { get; }
    public string Codecs { get; }
    public int Width { get; }
    public int Height { get; }
    public double FrameRate { get; }
    public long Bandwidth { get; }
    public byte[] MediaPlaylistUtf8 { get; }
    public HlsSegment Init { get; }
    public IReadOnlyList<HlsSegment> Segments { get; }

    internal HlsVariantSnapshot(HlsVariantInput input, string presentationId)
    {
        Id = input.Id;
        HasVideo = input.HasVideo;
        ContentType = input.HasVideo ? "video/mp4" : "audio/mp4";
        Codecs = input.Codecs;
        Width = input.Width;
        Height = input.Height;
        FrameRate = input.FrameRate;
        Bandwidth = input.Bandwidth;
        Init = input.Init;
        Segments = input.Segments;

        var targetDuration = Math.Max(1, (int)Math.Ceiling(
            input.Segments.Max(segment => segment.DurationSeconds)));
        var mediaSequence = input.Segments[0].Number;
        MediaPlaylistUtf8 = HlsMediaPlaylistBuilder.Build(
            presentationId,
            input.Segments.Select(segment => new HlsMediaSegmentInfo(segment.Number, segment.DurationSeconds)).ToArray(),
            mediaSequence,
            targetDuration,
            input.DiscontinuitySequence);
    }

    public bool TryAcquireInit(out HlsSegment? segment)
    {
        if (Init.TryAddRef())
        {
            segment = Init;
            return true;
        }

        segment = null;
        return false;
    }

    public bool TryAcquireSegment(long number, out HlsSegment? segment)
    {
        foreach (var candidate in Segments)
        {
            if (candidate.Number != number)
                continue;
            if (candidate.TryAddRef())
            {
                segment = candidate;
                return true;
            }
            break;
        }

        segment = null;
        return false;
    }
}

public sealed class HlsPresentationSnapshot
{
    private readonly Dictionary<string, HlsVariantSnapshot> _variants;

    public string PresentationId { get; }
    public byte[] MasterPlaylistUtf8 { get; }
    public IReadOnlyList<HlsVariantSnapshot> Variants { get; }

    internal HlsPresentationSnapshot(string presentationId, IReadOnlyList<HlsVariantInput> variants)
    {
        PresentationId = presentationId;
        Variants = variants
            .Select(input => new HlsVariantSnapshot(input, presentationId))
            .ToArray();
        _variants = Variants.ToDictionary(variant => variant.Id, StringComparer.Ordinal);
        MasterPlaylistUtf8 = HlsMasterPlaylistBuilder.Build(
            Variants.Select(variant => new HlsVariantManifestInfo(
                variant.Id,
                variant.Bandwidth,
                variant.Width,
                variant.Height,
                variant.FrameRate,
                variant.Codecs,
                $"{variant.Id}/media.m3u8")).ToArray());
    }

    public bool TryGetVariant(string variantId, out HlsVariantSnapshot? variant) =>
        _variants.TryGetValue(variantId, out variant);

    public bool TryAcquireInit(string presentationId, string variantId, out HlsSegment? segment)
    {
        if (!Matches(presentationId, variantId, out var variant))
        {
            segment = null;
            return false;
        }

        return variant.TryAcquireInit(out segment);
    }

    public bool TryAcquireSegment(
        string presentationId,
        string variantId,
        long number,
        out HlsSegment? segment)
    {
        if (!Matches(presentationId, variantId, out var variant))
        {
            segment = null;
            return false;
        }

        return variant.TryAcquireSegment(number, out segment);
    }

    private bool Matches(string presentationId, string variantId, out HlsVariantSnapshot variant)
    {
        if (!string.Equals(PresentationId, presentationId, StringComparison.Ordinal) ||
            !_variants.TryGetValue(variantId, out variant!))
        {
            variant = null!;
            return false;
        }

        return true;
    }
}
