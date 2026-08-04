using Microsoft.Extensions.Logging;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Models;
using NtStreamer.Infrastructure.Bitstream;
using SharpISOBMFF;
using SharpMP4.Builders;
using SharpMP4.Tracks;

namespace NtStreamer.Application.Mse;

/// <summary>
/// One instance per channel path (never per browser client). Muxes every published packet into
/// fragmented MP4 exactly once and fans the resulting init segment / fragments out to all attached
/// <see cref="MseWebSocketClient"/> instances without re-muxing per client.
/// </summary>
public sealed class Fmp4MuxerSubscriber : MediaSubscriberBase, ISubscriberGroup
{
    private sealed class TrackContext
    {
        public required MediaType MediaType { get; init; }
        public required uint TrackId { get; init; }
        public required uint Timescale { get; init; }
        public TimeSpan? LastTimestamp { get; set; }
        public ITrack Track { get; internal set; }

    }

    private readonly FragmentedBlobOutput _output;
    private readonly FragmentedMp4Builder _builder;
    private readonly Dictionary<int, TrackContext> _tracks;

    private readonly object _clientsLock = new();
    private readonly List<MseWebSocketClient> _clients = new();
    private byte[]? _cachedInitSegment;

    public event Action? Closed;

    public int ClientCount
    {
        get { lock (_clientsLock) return _clients.Count; }
    }

    public Fmp4MuxerSubscriber(IMediaChannel channel, ulong maxFragmentLengthInMs = 300, ILogger? logger = null)
        : base(channel, subscriberId: $"mse-muxer:{channel.Path}", trackIndices: GetSupportedTrackIndices(channel), logger: logger)
    {
        _output = new FragmentedBlobOutput();
        _output.OnFragmentReady += OnFragmentReady;
        _builder = new FragmentedMp4Builder(_output, maxFragmentLengthInMs, appendMovieFragmentRandomAccessBox: false);
        _tracks = new Dictionary<int, TrackContext>();
        foreach (var index in SubscribedTrackIndices)
        {
            var track = channel.GetTrackByIndex(index);
            if (track == null)
                continue;

            var sharpTrack = CreateSharpTrack(track);
            if (sharpTrack == null)
                continue;

            _builder.AddTrack(sharpTrack);
            _tracks[index] = new TrackContext
            {
                MediaType = track.MediaType,
                TrackId = sharpTrack.TrackID,
                Timescale = (uint)Math.Max(1, track.TimebaseDen),
                Track = sharpTrack
            };
        }
    }

    private static IEnumerable<int> GetSupportedTrackIndices(IMediaChannel channel) =>
        channel.Tracks.Where(IsSupportedCodec).Select(t => t.Index);

    private static bool IsSupportedCodec(MediaTrack track) =>
        track.CodecType is CodecType.H264 or CodecType.HEVC or CodecType.AAC;

    private static ITrack? CreateSharpTrack(MediaTrack track)
    {
        var timescale = (uint)Math.Max(1, track.TimebaseDen);

        ITrack? sharpTrack = track.CodecType switch
        {
            CodecType.H264 => new H264Track(timescale, (int)(timescale / 25)),
            CodecType.HEVC => new H265Track(timescale, (int)(timescale / 25)),
            CodecType.AAC when track is AudioTrack aac =>
                new AACTrack((byte)Math.Max(1, aac.Channels), timescale, (ushort)Math.Max(8, aac.BitsPerSample)),
            _ => null
        };

        if (sharpTrack is H264Track or H265Track)
        {
            foreach (var parameterSet in track.ParameterSets)
            {
                sharpTrack!.ProcessSample(parameterSet, out _, out _);
            }
        }

        return sharpTrack;
    }

    protected override ValueTask SendPacketAsync(PooledMediaPacket packet, CancellationToken cancellationToken)
    {
        if (!_tracks.TryGetValue(packet.StreamIndex, out var ctx))
            return ValueTask.CompletedTask;

        if (ctx.MediaType == MediaType.Video)
        {
            var sampleDuration = ComputeSampleDuration(ctx, packet.Timestamp);
            foreach (var nal in NalUnitReader.ExtractNalus(packet.DataMemory))
            {
                //_builder.ProcessTrackSample(ctx.TrackId, nal.ToArray(), sampleDuration);

                ctx.Track.ProcessSample(nal.ToArray(), out var processedSample, out var isRandomAccessPoint);
                if (processedSample != null)
                {
                    _builder.ProcessRawSample(ctx.TrackId, processedSample, sampleDuration, isRandomAccessPoint, new TemporaryMemory());
                }
            }
        }
        else
        {
            ctx.Track.ProcessSample(packet.DataMemory.ToArray(), out var processedSample, out var isRandomAccessPoint);
            if (processedSample != null)
            {
                _builder.ProcessRawSample(ctx.TrackId, processedSample, -1, isRandomAccessPoint, new TemporaryMemory());
            }
            //_builder.ProcessTrackSample(ctx.TrackId, packet.DataMemory.ToArray());
        }

        return ValueTask.CompletedTask;
    }

    private static int ComputeSampleDuration(TrackContext ctx, TimeSpan timestamp)
    {
        int duration = -1;
        if (ctx.LastTimestamp is { } last && timestamp > last)
        {
            duration = (int)Math.Round((timestamp - last).TotalSeconds * ctx.Timescale);
        }

        ctx.LastTimestamp = timestamp;
        return duration;
    }

    private void OnFragmentReady(object? sender, FragmentBlobEventArgs e)
    {
        // The muxer only comes into existence once the first client has already attached
        // (Fmp4MuxerRegistry creates it lazily), so the init segment (sequence 0) is always
        // produced after at least one client is already subscribed — it must be fanned out
        // here, not just cached, or that client (and every other already-attached client)
        // would never receive it. Late-joining clients still get it directly from the cache
        // in AddClient; the shared lock keeps a client from getting it delivered twice.
        MseWebSocketClient[] snapshot;
        lock (_clientsLock)
        {
            if (e.SequenceNumber == 0)
            {
                _cachedInitSegment = e.Data;
            }
            snapshot = _clients.ToArray();
        }

        foreach (var client in snapshot)
        {
            client.Enqueue(e.Data);
        }
    }

    public void AddClient(MseWebSocketClient client)
    {
        byte[]? initSegment;
        lock (_clientsLock)
        {
            _clients.Add(client);
            initSegment = _cachedInitSegment;
        }

        if (initSegment != null)
        {
            client.Enqueue(initSegment);
        }
    }

    public void RemoveClient(MseWebSocketClient client)
    {
        lock (_clientsLock)
        {
            _clients.Remove(client);
        }
    }

    public MseWebSocketClient[] GetClients()
    {
        lock (_clientsLock)
            return _clients.ToArray();
    }

    /// <summary>
    /// Мьюксер — один подписчик канала, но в метриках он должен быть представлен своими
    /// браузерными клиентами, а сам не фигурировать вовсе.
    /// </summary>
    public IEnumerable<ISubscriberIdentity> GetMembers() => GetClients();

    protected override void OnClosed()
    {
        MseWebSocketClient[] snapshot;
        lock (_clientsLock)
        {
            snapshot = _clients.ToArray();
            _clients.Clear();
        }

        foreach (var client in snapshot)
        {
            client.CloseDueToChannelClosed();
        }

        _output.OnFragmentReady -= OnFragmentReady;
        _output.Dispose();

        Closed?.Invoke();
    }
}
