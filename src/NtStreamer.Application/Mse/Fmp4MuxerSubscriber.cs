using Microsoft.Extensions.Logging;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Models;
using NtStreamer.Infrastructure.Bitstream;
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
        /// <summary>Номинальная длительность кадра в единицах <see cref="Timescale"/>.</summary>
        public required int NominalSampleDuration { get; init; }
        public ITrack Track { get; internal set; }

        /// <summary>
        /// Тайминги пакетов, чьи access unit ещё не вышли из кодек-трека. SharpMP4 закрывает AU
        /// только когда приходит первый NAL следующей картинки, поэтому очередной готовый сэмпл
        /// относится к САМОМУ СТАРОМУ незакрытому пакету, а не к тому, который скармливаем сейчас.
        /// </summary>
        public Queue<(TimeSpan Dts, TimeSpan Pts)> PendingTimings { get; } = new();
    }

    /// <summary>Используется, только если в SPS не оказалось VUI timing info.</summary>
    private const double FallbackFps = 25.0;

    private readonly FragmentedBlobOutput _output;
    private readonly CustomFragmentedMp4Builder _builder;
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
        _builder = new CustomFragmentedMp4Builder(_output, maxFragmentLengthInMs);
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
                // Именно тот timescale, что уедет в mdhd: SharpMP4 может его переопределить
                // (AACTrack, например, всегда приравнивает его к частоте дискретизации).
                // Длительности сэмплов считаются в этих же единицах, расходиться нельзя.
                Timescale = Math.Max(1u, sharpTrack.Timescale),
                NominalSampleDuration = Math.Max(1, sharpTrack.DefaultSampleDuration),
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

        ITrack? sharpTrack = null;
        if (track is VideoTrack videoTrack)
        {
            // FrameRate вычитывается из VUI timing info в SPS, которого во многих потоках нет —
            // тогда парсер отдаёт 0. Делить на него напрямую нельзя: (int)(x / 0.0) в .NET
            // насыщается до int.MaxValue, и трек получает чудовищный DefaultSampleDuration.
            // Это только фолбэк: реальная длительность каждого сэмпла считается из таймстемпов.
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
                CodecType.AAC => new AACTrack((byte)Math.Max(1, audioTrack.Channels), timescale, (ushort)Math.Max(8, audioTrack.BitsPerSample)),
                _ => null
            };
        }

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
            var pts = packet.Timestamp;
            var dts = packet.DecodeTimestamp ?? pts;

            // Ставим тайминги текущего пакета в очередь ДО скармливания NAL-ов: вышедший следом
            // access unit относится к предыдущему пакету, а его длительность — это дельта до
            // только что добавленного DTS.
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
                // Для AAC-LC длительность кадра ровно 1024 такта при timescale == частоте
                // дискретизации, и трек уже знает это как DefaultSampleDuration: -1 точнее,
                // чем дельта таймстемпов, которая гуляет из-за округления.
                _builder.ProcessRawSample(ctx.TrackId, processedSample, -1, isRandomAccessPoint);
            }
        }

        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// Забирает тайминги самого старого незакрытого пакета и переводит их в единицы timescale
    /// трека: длительность — дельта времён ДЕКОДИРОВАНИЯ до следующего пакета, смещение —
    /// PTS − DTS этого же пакета (для B-кадров оно ненулевое и уезжает в ctts).
    ///
    /// Медиавремя в fMP4 обязано расти монотонно, поэтому неположительная дельта (первый
    /// пакет, немонотонный источник, два AU из одного пакета) заменяется номинальной
    /// длительностью кадра, а не отдаётся как -1.
    /// </summary>
    private static (int Duration, int CompositionOffset) DequeueSampleTiming(TrackContext ctx)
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
