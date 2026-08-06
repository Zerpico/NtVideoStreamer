using SharpMP4.Builders;
using SharpMP4.Tracks;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Models;
using NtStreamer.Codec.Bitstream;

namespace NtStreamer.Codec.Muxer;

public sealed class Fmp4MuxerEngine : IFmp4MuxerEngine
{
    private const double FallbackFps = 25.0;

    private sealed class TrackCtx
    {
        public required uint TrackId { get; init; }
        public required MediaType MediaType { get; init; }
        public required uint Timescale { get; init; }
        public required int NominalSampleDuration { get; init; }
        public required ITrack Track { get; init; }
        public Queue<(TimeSpan Dts, TimeSpan Pts)> PendingTimings { get; } = new();
    }

    private readonly FragmentedBlobOutput _output;
    private readonly CustomFragmentedMp4Builder _builder;
    private readonly Dictionary<int, TrackCtx> _tracks = new();
    private readonly Action<byte[]> _onFragmentReady;

    public Fmp4MuxerEngine(ulong maxFragmentLengthInMs, Action<byte[]> onFragmentReady)
    {
        _onFragmentReady = onFragmentReady;
        _output = new FragmentedBlobOutput();
        _output.OnFragmentReady += OnFragmentReady;
        _builder = new CustomFragmentedMp4Builder(_output, maxFragmentLengthInMs);
    }

    public void InitializeTrack(MediaTrack track)
    {
        var timescale = (uint)Math.Max(1, track.TimebaseDen);
        ITrack? sharpTrack = null;

        if (track is VideoTrack videoTrack)
        {
            var fps = videoTrack.FrameRate > 0 ? videoTrack.FrameRate : FallbackFps;
            var defaultSampleDuration = (int)Math.Round(timescale / fps);

            sharpTrack = videoTrack.CodecType switch
            {
                CodecType.H264 => new H264Track(timescale, defaultSampleDuration),
                CodecType.HEVC => new H265Track(timescale, defaultSampleDuration),
                CodecType.VVC => new H266Track(timescale, defaultSampleDuration),
                CodecType.AV1 => new AV1Track(timescale, defaultSampleDuration),
                _ => null
            };
        }
        else if (track is AudioTrack audioTrack)
        {
            sharpTrack = audioTrack.CodecType switch
            {
                CodecType.AAC => new AACTrack(
                    (byte)Math.Max(1, audioTrack.Channels),
                    timescale,
                    (ushort)Math.Max(8, audioTrack.BitsPerSample)),
                _ => null
            };
        }

        if (sharpTrack == null)
            return;

        foreach (var parameterSet in track.ParameterSets)
        {
            sharpTrack.ProcessSample(parameterSet, out _, out _);
        }

        _builder.AddTrack(sharpTrack);

        _tracks[track.Index] = new TrackCtx
        {
            TrackId = sharpTrack.TrackID,
            MediaType = track.MediaType,
            Timescale = Math.Max(1u, sharpTrack.Timescale),
            NominalSampleDuration = Math.Max(1, sharpTrack.DefaultSampleDuration),
            Track = sharpTrack
        };
    }

    public void ProcessPacket(PooledMediaPacket packet)
    {
        if (!_tracks.TryGetValue(packet.StreamIndex, out var ctx))
            return;

        if (ctx.MediaType == MediaType.Video)
        {
            var pts = packet.Timestamp;
            var dts = packet.DecodeTimestamp ?? pts;
            ctx.PendingTimings.Enqueue((dts, pts));

            foreach (var nal in NalUnitReader.ExtractNalus(packet.DataMemory))
            {
                ctx.Track.ProcessSample(nal.ToArray(), out var processedSample, out var isRandomAccessPoint);
                if (processedSample == null)
                    continue;

                var (duration, compositionOffset) = DequeueSampleTiming(ctx);
                _builder.ProcessRawSample(ctx.TrackId, processedSample, duration, isRandomAccessPoint, compositionOffset);
            }
        }
        else
        {
            ctx.Track.ProcessSample(packet.DataMemory.ToArray(), out var processedSample, out var isRandomAccessPoint);
            if (processedSample != null)
            {
                _builder.ProcessRawSample(ctx.TrackId, processedSample, -1, isRandomAccessPoint);
            }
        }
    }

    public void Flush()
    {
        _builder.FinalizeMedia();
    }

    private static (int Duration, int CompositionOffset) DequeueSampleTiming(TrackCtx ctx)
    {
        if (ctx.PendingTimings.Count == 0)
            return (ctx.NominalSampleDuration, 0);

        var sample = ctx.PendingTimings.Dequeue();

        var duration = ctx.NominalSampleDuration;
        if (ctx.PendingTimings.Count > 0)
        {
            var next = ctx.PendingTimings.Peek();
            var ticks = ToTimescale(next.Dts - sample.Dts, ctx.Timescale);
            if (ticks > 0)
                duration = ticks;
        }

        var compositionOffset = Math.Max(0, ToTimescale(sample.Pts - sample.Dts, ctx.Timescale));
        return (duration, compositionOffset);
    }

    private static int ToTimescale(TimeSpan value, uint timescale) =>
        (int)Math.Round(value.TotalSeconds * timescale);

    private void OnFragmentReady(object? sender, FragmentBlobEventArgs e)
    {
        _onFragmentReady(e.Data);
    }

    public void Dispose()
    {
        _output.OnFragmentReady -= OnFragmentReady;
        _output.Dispose();
    }
}
