using System.Buffers;
using Mp4BoxKit;
using NtStreamer.Codec.Bitstream;
using NtStreamer.Codec.Muxer.Fmp4;
using NtStreamer.Core.Models;
using CoreMediaType = NtStreamer.Core.Models.MediaType;

namespace NtStreamer.Codec.Muxer.Segmented;

/// <summary>
/// Однотрековый fMP4-writer для сегментной доставки (DASH/HLS): отдаёт наружу
/// init- и media-сегменты в <see cref="Fmp4SegmentOwnership.Consumer"/>-владении.
/// </summary>
public sealed class SegmentedFmp4TrackWriter : IDisposable
{
    private static readonly TimeSpan MaxDtsCorrection = TimeSpan.FromMilliseconds(100);

    private readonly MediaTrack _track;
    private readonly TrackId _trackId;
    private readonly uint _timescale;
    private readonly TimeSpan _epoch;
    private readonly Mp4FragmentedWriter _writer;
    private bool _completed;

    public SegmentedFmp4TrackWriter(
        MediaTrack track,
        TimeSpan segmentDuration,
        TimeSpan epoch,
        Action<Fmp4Segment> onSegmentReady,
        MemoryPool<byte>? bufferPool = null)
        : this(track, segmentDuration, epoch, onSegmentReady, bufferPool, manualFragmentBoundary: false)
    {
    }

    public SegmentedFmp4TrackWriter(
        MediaTrack track,
        TimeSpan segmentDuration,
        TimeSpan epoch,
        Action<Fmp4Segment> onSegmentReady,
        bool manualFragmentBoundary)
        : this(track, segmentDuration, epoch, onSegmentReady, bufferPool: null, manualFragmentBoundary)
    {
    }

    public SegmentedFmp4TrackWriter(
        MediaTrack track,
        TimeSpan segmentDuration,
        TimeSpan epoch,
        Action<Fmp4Segment> onSegmentReady,
        MemoryPool<byte>? bufferPool,
        bool manualFragmentBoundary)
    {
        ArgumentNullException.ThrowIfNull(track);
        ArgumentNullException.ThrowIfNull(onSegmentReady);
        if (segmentDuration <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(segmentDuration));
        if (track.MediaType is not (CoreMediaType.Video or CoreMediaType.Audio))
            throw new NotSupportedException("Segmented fMP4 supports video and audio tracks only.");

        _track = track;
        _timescale = (uint)Math.Max(1, track.TimebaseDen);
        _epoch = epoch;

        var options = new Mp4FragmentedWriterOptions
        {
            FragmentBoundary = manualFragmentBoundary
                ? Fmp4FragmentBoundary.Manual
                : track.MediaType == CoreMediaType.Video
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

        var configuration = Fmp4CodecSetup.CreateConfiguration(track);
        _trackId = track switch
        {
            VideoTrack video => _writer.AddVideo(new VideoTrackOptions(
                Fmp4CodecSetup.ToMp4Codec(track.CodecType),
                video.Width,
                video.Height,
                _timescale,
                configuration)),
            AudioTrack audio => _writer.AddAudio(new AudioTrackOptions(
                Fmp4CodecSetup.ToMp4Codec(track.CodecType),
                audio.Channels,
                audio.SampleRate,
                Math.Max(8, audio.BitsPerSample),
                _timescale,
                configuration)),
            _ => throw new NotSupportedException("Segmented fMP4 supports video and audio tracks only.")
        };
    }

    public void WritePacket(PooledMediaPacket packet)
    {
        ArgumentNullException.ThrowIfNull(packet);
        if (_completed || packet.DataLength <= 0)
            return;

        _track.TryUpdateFromAccessUnit(packet.DataMemory, packet.IsKeyPacket);

        var dts = ToTicks((packet.DecodeTimestamp ?? packet.Timestamp) - _epoch, _timescale);
        if (dts < 0)
            return;
        var pts = Math.Max(0, ToTicks(packet.Timestamp - _epoch, _timescale));
        var duration = packet.Duration is { } packetDuration && packetDuration > TimeSpan.Zero
            ? checked((int)Math.Clamp(ToTicks(packetDuration, _timescale), 1, int.MaxValue))
            : (int?)null;
        var isVideo = _track.MediaType == CoreMediaType.Video;
        var isKey = isVideo &&
            (packet.IsKeyPacket || Fmp4CodecSetup.DetectRandomAccess(_track.CodecType, packet.DataMemory));
        var flags = isKey ? SampleFlags.KeyFrame : SampleFlags.None;

        if (_track.CodecType is CodecType.H264 or CodecType.HEVC)
        {
            var nalus = NalUnitReader.ExtractNalus(packet.DataMemory);
            _writer.WriteSampleNalUnits(_trackId, nalus, pts, dts, flags, duration);
        }
        else
        {
            _writer.WriteSample(_trackId, packet.DataMemory.Span, pts, dts, flags, duration);
        }
    }

    public void Flush()
    {
        if (_completed)
            return;
        _writer.FlushFragment();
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
