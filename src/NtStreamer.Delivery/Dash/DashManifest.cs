using System.Globalization;
using System.Text;
using System.Xml;
using NtStreamer.Core.Configuration;
using NtStreamer.Core.Models;

namespace NtStreamer.Delivery.Dash;

/// <summary>Один media-сегмент в MPD: номер и таймлайн в тиках представления.</summary>
public sealed record DashSegmentInfo(uint Number, long EarliestPresentationTime, long Duration);

/// <summary>Описание представления для генерации MPD.</summary>
public sealed record DashManifestRepresentation(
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
    IReadOnlyList<DashSegmentInfo> Segments);

/// <summary>Генерация динамического live-MPD (SegmentTemplate + SegmentTimeline).</summary>
public static class DashManifestBuilder
{
    private const string DashNamespace = "urn:mpeg:dash:schema:mpd:2011";
    private const string LiveProfile = "urn:mpeg:dash:profile:isoff-live:2011";

    public static byte[] Build(
        string presentationId,
        DateTimeOffset availabilityStartTime,
        DateTimeOffset publishTime,
        MuxerConfig config,
        IReadOnlyList<DashManifestRepresentation> representations)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(presentationId);
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(representations);
        if (representations.Count == 0)
            throw new ArgumentException("At least one representation is required.", nameof(representations));

        var segmentMs = Math.Max(1000, config.SegmentDurationMs);
        var windowMs = Math.Max(1, config.WindowSegments) * (long)segmentMs;
        var minUpdateMs = Math.Max(1000, segmentMs / 2);

        using var stream = new MemoryStream();
        using (var writer = XmlWriter.Create(stream, new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            Indent = false,
            OmitXmlDeclaration = false
        }))
        {
            writer.WriteStartDocument();
            writer.WriteStartElement("MPD", DashNamespace);
            writer.WriteAttributeString("type", "dynamic");
            writer.WriteAttributeString("profiles", LiveProfile);
            writer.WriteAttributeString("availabilityStartTime", FormatUtc(availabilityStartTime));
            writer.WriteAttributeString("publishTime", FormatUtc(publishTime));
            writer.WriteAttributeString("minimumUpdatePeriod", FormatDuration(TimeSpan.FromMilliseconds(minUpdateMs)));
            writer.WriteAttributeString("minBufferTime", FormatDuration(TimeSpan.FromMilliseconds(segmentMs)));
            writer.WriteAttributeString("timeShiftBufferDepth", FormatDuration(TimeSpan.FromMilliseconds(windowMs)));
            writer.WriteAttributeString("suggestedPresentationDelay", FormatDuration(TimeSpan.FromMilliseconds(segmentMs)));

            writer.WriteStartElement("Period", DashNamespace);
            writer.WriteAttributeString("id", "0");
            writer.WriteAttributeString("start", "PT0S");

            foreach (var rep in representations)
            {
                if (rep.Segments.Count == 0)
                    continue;

                var isVideo = rep.MediaType == MediaType.Video;
                writer.WriteStartElement("AdaptationSet", DashNamespace);
                writer.WriteAttributeString("id", rep.Id);
                writer.WriteAttributeString("contentType", isVideo ? "video" : "audio");
                writer.WriteAttributeString("segmentAlignment", "true");
                writer.WriteAttributeString("startWithSAP", "1");

                writer.WriteStartElement("Representation", DashNamespace);
                writer.WriteAttributeString("id", rep.Id);
                writer.WriteAttributeString("mimeType", isVideo ? "video/mp4" : "audio/mp4");
                writer.WriteAttributeString("codecs", rep.Codecs);
                writer.WriteAttributeString("bandwidth", Math.Max(1L, rep.Bandwidth).ToString(CultureInfo.InvariantCulture));
                if (isVideo)
                {
                    if (rep.Width > 0)
                        writer.WriteAttributeString("width", rep.Width.ToString(CultureInfo.InvariantCulture));
                    if (rep.Height > 0)
                        writer.WriteAttributeString("height", rep.Height.ToString(CultureInfo.InvariantCulture));
                    if (rep.FrameRate > 0)
                        writer.WriteAttributeString("frameRate",
                            rep.FrameRate.ToString("0.###", CultureInfo.InvariantCulture));
                }
                else
                {
                    if (rep.SampleRate > 0)
                        writer.WriteAttributeString("audioSamplingRate",
                            rep.SampleRate.ToString(CultureInfo.InvariantCulture));

                    writer.WriteStartElement("AudioChannelConfiguration", DashNamespace);
                    writer.WriteAttributeString("schemeIdUri",
                        "urn:mpeg:dash:23003:3:audio_channel_configuration:2011");
                    writer.WriteAttributeString("value",
                        Math.Max(1, rep.Channels).ToString(CultureInfo.InvariantCulture));
                    writer.WriteEndElement();
                }

                var timescale = rep.TimeScale > 0 ? rep.TimeScale : 1000u;
                writer.WriteStartElement("SegmentTemplate", DashNamespace);
                writer.WriteAttributeString("timescale", timescale.ToString(CultureInfo.InvariantCulture));
                writer.WriteAttributeString("initialization", $"init/{rep.Id}/{presentationId}");
                writer.WriteAttributeString("media", $"segments/{rep.Id}/{presentationId}/$Number$.m4s");
                writer.WriteAttributeString("startNumber",
                    rep.Segments[0].Number.ToString(CultureInfo.InvariantCulture));

                writer.WriteStartElement("SegmentTimeline", DashNamespace);
                foreach (var segment in rep.Segments)
                {
                    writer.WriteStartElement("S", DashNamespace);
                    writer.WriteAttributeString("t",
                        segment.EarliestPresentationTime.ToString(CultureInfo.InvariantCulture));
                    writer.WriteAttributeString("d",
                        Math.Max(1, segment.Duration).ToString(CultureInfo.InvariantCulture));
                    writer.WriteEndElement();
                }

                writer.WriteEndElement(); // SegmentTimeline
                writer.WriteEndElement(); // SegmentTemplate
                writer.WriteEndElement(); // Representation
                writer.WriteEndElement(); // AdaptationSet
            }

            writer.WriteEndElement(); // Period
            writer.WriteEndElement(); // MPD
            writer.WriteEndDocument();
        }

        return stream.ToArray();
    }

    private static string FormatUtc(DateTimeOffset value) =>
        value.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    private static string FormatDuration(TimeSpan value) =>
        "PT" + value.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture) + "S";
}
