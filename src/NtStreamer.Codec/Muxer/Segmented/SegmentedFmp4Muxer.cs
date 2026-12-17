using System.Buffers;
using Mp4BoxKit;
using NtStreamer.Codec.Bitstream;
using NtStreamer.Codec.Muxer.Fmp4;
using NtStreamer.Core.Models;
using CoreMediaType = NtStreamer.Core.Models.MediaType;

namespace NtStreamer.Codec.Muxer.Segmented;

/// <summary>
/// Мультитрековый fMP4-writer для сегментной HLS-доставки: отдаёт init- и media-сегменты
/// в <see cref="Fmp4SegmentOwnership.Consumer"/>-владении с синхронным A/V в одном сегменте.
/// </summary>
public sealed class SegmentedFmp4Muxer : IDisposable
{
    private static readonly TimeSpan MaxDtsCorrection = TimeSpan.FromMilliseconds(100);

    private readonly record struct TrackEntry(MediaTrack Track, TrackId TrackId, uint Timescale);

    private readonly Dictionary<int, TrackEntry> _tracks;
    private readonly TimeSpan _epoch;
    private readonly Mp4FragmentedWriter _writer;
    private bool _completed;

    public SegmentedFmp4Muxer(
        IReadOnlyList<MediaTrack> tracks,
        TimeSpan segmentDuration,
        TimeSpan epoch,
        Action<Fmp4Segment> onSegmentReady,
        MemoryPool<byte>? bufferPool = null)
    {
        ArgumentNullException.ThrowIfNull(tracks);
        ArgumentNullException.ThrowIfNull(onSegmentReady);
        if (tracks.Count == 0)
            throw new ArgumentException("At least one track is required.", nameof(tracks));
        if (segmentDuration <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(segmentDuration));

        _epoch = epoch;
        var hasVideo = tracks.Any(track => track.MediaType == CoreMediaType.Video);
        var options = new Mp4FragmentedWriterOptions
        {
            FragmentBoundary = hasVideo
                ? Fmp4FragmentBoundary.KeyFrameAfterTargetDuration
                : Fmp4FragmentBoundary.TargetDuration,
            TargetFragmentDuration = segmentDuration,
            WriteSegmentType = true,
            WriteSegmentIndex = false,
            WriteRandomAccessIndex = false,
            MaxDtsCorrection = MaxDtsCorrection,
            DurationFollowsDts = true,
            SegmentOwnership = Fmp4SegmentOwnership.Consumer,
            SegmentBufferPool = bufferPool ?? PinnedSegmentMemoryPool.Instance
        };
        _writer = new Mp4FragmentedWriter(onSegmentReady, options);
        _tracks = new Dictionary<int, TrackEntry>(tracks.Count);

        try
        {
            foreach (var track in tracks.OrderBy(track => track.Index))
            {
                if (track.MediaType is not (CoreMediaType.Video or CoreMediaType.Audio))
                    throw new NotSupportedException("Segmented fMP4 supports video and audio tracks only.");

                var timescale = (uint)Math.Max(1, track.TimebaseDen);
                var configuration = Fmp4CodecSetup.CreateConfiguration(track);
                var trackId = track switch
                {
                    VideoTrack video => _writer.AddVideo(new VideoTrackOptions(
                        Fmp4CodecSetup.ToMp4Codec(track.CodecType),
                        video.Width,
                        video.Height,
                        timescale,
                        configuration)),
                    AudioTrack audio => _writer.AddAudio(new AudioTrackOptions(
                        Fmp4CodecSetup.ToMp4Codec(track.CodecType),
                        audio.Channels,
                        audio.SampleRate,
                        Math.Max(8, audio.BitsPerSample),
                        timescale,
                        configuration)),
                    _ => throw new NotSupportedException("Segmented fMP4 supports video and audio tracks only.")
                };
                _tracks[track.Index] = new TrackEntry(track, trackId, timescale);
            }
        }
        catch
        {
            _writer.Dispose();
            throw;
        }
    }

    public void WritePacket(PooledMediaPacket packet)
    {
        ArgumentNullException.ThrowIfNull(packet);
        if (_completed || packet.DataLength <= 0 || !_tracks.TryGetValue(packet.StreamIndex, out var entry))
            return;

        var track = entry.Track;
        track.TryUpdateFromAccessUnit(packet.DataMemory, packet.IsKeyPacket);

        var dts = ToTicks((packet.DecodeTimestamp ?? packet.Timestamp) - _epoch, entry.Timescale);
        if (dts < 0)
            return;
        var pts = Math.Max(0, ToTicks(packet.Timestamp - _epoch, entry.Timescale));
        var duration = packet.Duration is { } packetDuration && packetDuration > TimeSpan.Zero
            ? checked((int)Math.Clamp(ToTicks(packetDuration, entry.Timescale), 1, int.MaxValue))
            : (int?)null;
        var isVideo = track.MediaType == CoreMediaType.Video;
        var isKey = isVideo &&
            (packet.IsKeyPacket || Fmp4CodecSetup.DetectRandomAccess(track.CodecType, packet.DataMemory));
        var flags = isKey ? SampleFlags.KeyFrame : SampleFlags.None;

        if (track.CodecType is CodecType.H264 or CodecType.HEVC)
        {
            var nalus = NalUnitReader.ExtractNalus(packet.DataMemory);
            _writer.WriteSampleNalUnits(entry.TrackId, nalus, pts, dts, flags, duration);
        }
        else
        {
            _writer.WriteSample(entry.TrackId, packet.DataMemory.Span, pts, dts, flags, duration);
        }
    }

    public void Complete()
    {
        if (_completed)
            return;
        _completed = true;
        _writer.Complete();
    }

    public void Dispose()
    {
        _writer.Dispose();
        _completed = true;
    }

    private static long ToTicks(TimeSpan value, uint timescale) =>
        checked((long)Math.Round(value.TotalSeconds * timescale));
}
