using NtStreamer.Core.Configuration;
using NtStreamer.Core.Models;

namespace NtStreamer.Delivery.Dash;

internal sealed record DashRepresentationInput(
    string Id,
    MediaType MediaType,
    CodecType CodecType,
    string Codecs,
    int Width,
    int Height,
    double FrameRate,
    int SampleRate,
    int Channels,
    long Bandwidth,
    uint TimeScale,
    DashSegment Init,
    IReadOnlyList<DashSegment> Segments);

public sealed class DashRepresentationSnapshot
{
    public string Id { get; }
    public MediaType MediaType { get; }
    public CodecType CodecType { get; }
    public string Codecs { get; }
    public int Width { get; }
    public int Height { get; }
    public double FrameRate { get; }
    public int SampleRate { get; }
    public int Channels { get; }
    public long Bandwidth { get; }
    public uint TimeScale { get; }
    public DashSegment Init { get; }
    public IReadOnlyList<DashSegment> Segments { get; }

    internal DashRepresentationSnapshot(DashRepresentationInput input)
    {
        Id = input.Id;
        MediaType = input.MediaType;
        CodecType = input.CodecType;
        Codecs = input.Codecs;
        Width = input.Width;
        Height = input.Height;
        FrameRate = input.FrameRate;
        SampleRate = input.SampleRate;
        Channels = input.Channels;
        Bandwidth = input.Bandwidth;
        TimeScale = input.TimeScale;
        Init = input.Init;
        Segments = input.Segments;
    }

    public bool TryAcquireInit(out DashSegment? segment)
    {
        if (Init.TryAddRef())
        {
            segment = Init;
            return true;
        }

        segment = null;
        return false;
    }

    public bool TryAcquireSegment(long number, out DashSegment? segment)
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

public sealed class DashPresentationSnapshot
{
    private readonly Dictionary<string, DashRepresentationSnapshot> _representations;

    public string PresentationId { get; }
    public DateTimeOffset AvailabilityStartTime { get; }
    public byte[] ManifestUtf8 { get; }
    public IReadOnlyList<DashRepresentationSnapshot> Representations { get; }

    internal DashPresentationSnapshot(
        string presentationId,
        DateTimeOffset availabilityStartTime,
        DateTimeOffset publishTime,
        MuxerConfig config,
        IReadOnlyList<DashRepresentationInput> representations)
    {
        PresentationId = presentationId;
        AvailabilityStartTime = availabilityStartTime;
        Representations = representations
            .Select(input => new DashRepresentationSnapshot(input))
            .ToArray();
        _representations = Representations.ToDictionary(rep => rep.Id, StringComparer.Ordinal);
        ManifestUtf8 = DashManifestBuilder.Build(
            presentationId,
            availabilityStartTime,
            publishTime,
            config,
            Representations.Select(rep => new DashManifestRepresentation(
                rep.Id,
                rep.MediaType,
                rep.CodecType,
                rep.Codecs,
                rep.Width,
                rep.Height,
                rep.FrameRate,
                rep.SampleRate,
                rep.Channels,
                rep.Bandwidth,
                rep.TimeScale,
                rep.Segments.Select(segment => new DashSegmentInfo(
                    segment.Number,
                    segment.EarliestPresentationTime,
                    segment.Duration)).ToArray())).ToArray());
    }

    public bool TryAcquireInit(string presentationId, string representation, out DashSegment? segment)
    {
        if (!Matches(presentationId, representation, out var rep))
        {
            segment = null;
            return false;
        }

        return rep.TryAcquireInit(out segment);
    }

    public bool TryAcquireSegment(
        string presentationId,
        string representation,
        long number,
        out DashSegment? segment)
    {
        if (!Matches(presentationId, representation, out var rep))
        {
            segment = null;
            return false;
        }

        return rep.TryAcquireSegment(number, out segment);
    }

    private bool Matches(string presentationId, string representation, out DashRepresentationSnapshot rep)
    {
        if (!string.Equals(PresentationId, presentationId, StringComparison.Ordinal) ||
            !_representations.TryGetValue(representation, out rep!))
        {
            rep = null!;
            return false;
        }

        return true;
    }
}
