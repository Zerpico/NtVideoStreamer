using Microsoft.Extensions.Logging;
using Mp4BoxKit;
using NtStreamer.Application;
using NtStreamer.Codec.Muxer.Fmp4;
using NtStreamer.Codec.Muxer.Segmented;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Abstractions.Telemetry;
using NtStreamer.Core.Configuration;
using NtStreamer.Core.Models;
using NtStreamer.Core.Models.Delivery;
using NtStreamer.Delivery.Common.Clients;
using CoreMediaType = NtStreamer.Core.Models.MediaType;

namespace NtStreamer.Delivery.Dash;

/// <summary>
/// Один live-упаковщик DASH на канал: подписывается на первые видео/аудио треки,
/// пишет их отдельными fMP4-представлениями и публикует неизменяемые снапшоты MPD.
/// </summary>
public sealed class DashStreamPackager : MediaSubscriberBase, ISubscriberGroup
{
    private sealed record StartupPacket(int TrackIndex, PooledMediaPacket Packet);

    private const int MaxStartupPackets = 4096;
    private const long MaxStartupBytes = 32L * 1024 * 1024;

    private readonly object _gate = new();
    private readonly DashStreamRegistry _registry;
    private readonly TtlClientSessionTracker _clients;
    private readonly MuxerConfig _config;
    private readonly TimeSpan _segmentDuration;
    private readonly IReadOnlyList<MediaTrack> _selectedTracks;
    private readonly Dictionary<int, MediaTrack> _tracksByIndex;
    private readonly Dictionary<int, SegmentedFmp4TrackWriter> _writers = new();
    private readonly Dictionary<DashRepresentationId, DashSegment?> _initSegments = new();
    private readonly Dictionary<DashRepresentationId, Queue<DashSegment>> _windows = new();
    private readonly Dictionary<DashRepresentationId, long> _bandwidth = new();
    private readonly Dictionary<int, int> _configVersions = new();
    private readonly Queue<StartupPacket> _startup = new();

    private DashPresentationSnapshot? _snapshot;
    private TaskCompletionSource<DashPresentationSnapshot?> _readyTcs = NewReadyTcs();
    private string _presentationId = NewPresentationId();
    private DateTimeOffset? _availabilityStartTime;
    private TimeSpan? _epoch;
    private TimeSpan _latestMediaDts;
    private long _startupBytes;
    private long _lastAccessUtcTicks = DateTimeOffset.UtcNow.UtcDateTime.Ticks;
    private bool _timelineStarted;
    private bool _restarting;
    private bool _suppressSnapshotUpdate;
    private int _closed;

    public event Action? Closed;

    public string ChannelPath => Channel.Path;
    public bool IsClosed => Volatile.Read(ref _closed) != 0;
    public override MediaSubscriberStartupMode StartupMode => MediaSubscriberStartupMode.Snapshot;
    public DateTimeOffset LastAccessUtc =>
        new(Interlocked.Read(ref _lastAccessUtcTicks), TimeSpan.Zero);
    public DashPresentationSnapshot? CurrentSnapshot => Volatile.Read(ref _snapshot);

    public DashStreamPackager(
        IMediaChannel channel,
        IReadOnlyList<MediaTrack> selectedTracks,
        MuxerConfig config,
        DashStreamRegistry registry,
        ILogger<DashStreamPackager> logger,
        IMetricsSink? metricsSink = null)
        : base(channel,
            subscriberId: $"dash:{channel.Path}",
            trackIndices: selectedTracks.Select(track => track.Index).ToArray(),
            logger: logger)
    {
        ArgumentNullException.ThrowIfNull(selectedTracks);
        ArgumentNullException.ThrowIfNull(config);
        _selectedTracks = selectedTracks;
        _tracksByIndex = selectedTracks.ToDictionary(track => track.Index);
        _config = config;
        _segmentDuration = TimeSpan.FromMilliseconds(Math.Max(1, config.SegmentDurationMs));
        _registry = registry;
        _clients = new TtlClientSessionTracker(
            metricsSink,
            TimeSpan.FromSeconds(Math.Clamp(config.IdleTimeoutSeconds, 60, 120)));
    }

    public void Touch() =>
        Interlocked.Exchange(ref _lastAccessUtcTicks, DateTimeOffset.UtcNow.UtcDateTime.Ticks);

    /// <summary>
    /// Возвращает логическую HTTP-сессию зрителя по ключу IP + User-Agent.
    /// Повторные запросы в пределах TTL обновляют её LastSeen и не создают новой.
    /// </summary>
    public TtlClientSession? TouchClient(
        string? remoteAddress,
        string? userAgent,
        string? remoteEndPoint = null) =>
        IsClosed
            ? null
            : _clients.Touch($"dash:{Channel.Path}", remoteAddress, userAgent, remoteEndPoint);

    public IEnumerable<ISubscriberIdentity> GetMembers() => _clients.Snapshot();

    internal void CleanupClients(DateTimeOffset now) => _clients.Cleanup(now);

    public async Task<DashPresentationSnapshot?> WaitForReadyAsync(
        TimeSpan timeout, CancellationToken cancellationToken)
    {
        var snapshot = Volatile.Read(ref _snapshot);
        if (snapshot is not null)
            return snapshot;

        TaskCompletionSource<DashPresentationSnapshot?> ready;
        lock (_gate)
        {
            snapshot = _snapshot;
            if (snapshot is not null)
                return snapshot;
            if (IsClosed)
                return null;
            ready = _readyTcs;
        }

        try
        {
            return await ready.Task.WaitAsync(timeout, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            return null;
        }
    }

    protected override ValueTask SendPacketAsync(PooledMediaPacket packet, CancellationToken cancellationToken)
    {
        if (!_tracksByIndex.TryGetValue(packet.StreamIndex, out var track))
            return ValueTask.CompletedTask;

        var close = false;
        lock (_gate)
        {
            if (IsClosed)
                return ValueTask.CompletedTask;

            try
            {
                track.TryUpdateFromAccessUnit(packet.DataMemory, packet.IsKeyPacket);
            }
            catch (Exception ex)
            {
                Logger.LogDebug(ex, "DASH track {Track} failed to parse access unit on '{Path}'",
                    track.Index, Channel.Path);
            }

            if (_timelineStarted &&
                _configVersions.TryGetValue(track.Index, out var version) &&
                version != track.ConfigVersion)
            {
                RestartPresentation();
            }

            if (_timelineStarted)
            {
                if (_epoch is { } epoch)
                {
                    var relative = Dts(packet) - epoch;
                    if (relative > _latestMediaDts)
                        _latestMediaDts = relative;
                }
                if (_writers.TryGetValue(track.Index, out var writer))
                    writer.WritePacket(packet);
                return ValueTask.CompletedTask;
            }

            if (_startup.Count >= MaxStartupPackets ||
                _startupBytes + packet.DataLength > MaxStartupBytes)
            {
                Logger.LogWarning(
                    "DASH startup buffer limit exceeded on '{Path}' (packets={Count}, bytes={Bytes}); closing stream",
                    Channel.Path, _startup.Count, _startupBytes);
                close = true;
            }
            else
            {
                packet.AddReference();
                _startup.Enqueue(new StartupPacket(track.Index, packet));
                _startupBytes += packet.DataLength;
                TryStartPresentation();
            }
        }

        if (close)
            Dispose();
        return ValueTask.CompletedTask;
    }

    private void TryStartPresentation()
    {
        if (_timelineStarted || _startup.Count == 0)
            return;

        foreach (var track in _selectedTracks)
        {
            if (!track.IsConfigReady || !Fmp4CodecInfo.CanConfigure(track))
                return;
        }

        var video = _selectedTracks.FirstOrDefault(track => track.MediaType == CoreMediaType.Video);
        TimeSpan epoch;
        if (video is not null)
        {
            StartupPacket? keyPacket = null;
            foreach (var item in _startup)
            {
                if (item.TrackIndex == video.Index &&
                    item.Packet.DataLength > 0 &&
                    IsKeyFrame(video, item.Packet))
                {
                    keyPacket = item;
                    break;
                }
            }
            if (keyPacket is null)
                return;
            epoch = Dts(keyPacket.Packet);
        }
        else
        {
            epoch = Dts(_startup.Peek().Packet);
        }

        try
        {
            var hasVideo = _selectedTracks.Any(track => track.MediaType == CoreMediaType.Video);
            foreach (var track in _selectedTracks)
            {
                var repId = RepresentationId(track);
                _configVersions[track.Index] = track.ConfigVersion;
                _initSegments[repId] = null;
                _windows[repId] = new Queue<DashSegment>();
                _bandwidth[repId] = 1;
                _writers[track.Index] = new SegmentedFmp4TrackWriter(
                    track,
                    _segmentDuration,
                    epoch,
                    segment => OnSegment(repId, segment),
                    bufferPool: null,
                    manualFragmentBoundary: hasVideo && track.MediaType == CoreMediaType.Audio);
            }
        }
        catch
        {
            foreach (var writer in _writers.Values)
            {
                try { writer.Dispose(); } catch { }
            }
            _writers.Clear();
            throw;
        }

        _epoch = epoch;
        _latestMediaDts = TimeSpan.Zero;
        _availabilityStartTime = null;
        _timelineStarted = true;

        while (_startup.TryDequeue(out var item))
        {
            _startupBytes -= item.Packet.DataLength;
            try
            {
                var dts = Dts(item.Packet);
                if (dts < epoch ||
                    !_writers.TryGetValue(item.TrackIndex, out var writer) ||
                    item.Packet.DataLength <= 0)
                {
                    continue;
                }
                var relative = dts - epoch;
                if (relative > _latestMediaDts)
                    _latestMediaDts = relative;
                writer.WritePacket(item.Packet);
            }
            finally
            {
                item.Packet.ReleaseReference();
            }
        }
        _startupBytes = 0;
    }

    private void RestartPresentation()
    {
        if (!_timelineStarted)
            return;
        var previousReady = _readyTcs;
        _restarting = true;
        try
        {
            foreach (var writer in _writers.Values)
            {
                try { writer.Dispose(); } catch (Exception ex)
                {
                    Logger.LogDebug(ex, "DASH writer dispose failed during restart on '{Path}'", Channel.Path);
                }
            }
            _writers.Clear();
            ReleaseStartup();
            ReleaseSegments();
            _snapshot = null;
            _timelineStarted = false;
            _epoch = null;
            _latestMediaDts = TimeSpan.Zero;
            _availabilityStartTime = null;
            _configVersions.Clear();
            _presentationId = NewPresentationId();
            _readyTcs = NewReadyTcs();
            previousReady.TrySetResult(null);
        }
        finally
        {
            _restarting = false;
        }
    }

    private bool TryReserveSegment(int length)
    {
        if (_registry.TryReserve(length))
            return true;
        while (TrimOldestSegment())
        {
            if (_registry.TryReserve(length))
                return true;
        }
        return false;
    }

    private bool TrimOldestSegment()
    {
        foreach (var queue in _windows.Values)
        {
            if (queue.Count == 0)
                continue;
            queue.Dequeue().Release();
            return true;
        }
        return false;
    }

    private void OnSegment(DashRepresentationId representationId, Fmp4Segment segment)
    {
        lock (_gate)
        {
            if (IsClosed || _restarting || !_timelineStarted ||
                segment.Kind is not (Fmp4SegmentKind.Initialization or Fmp4SegmentKind.Media))
            {
                segment.Dispose();
                return;
            }

            var length = segment.Data.Length;
            if (!TryReserveSegment(length))
            {
                segment.Dispose();
                if (!_suppressSnapshotUpdate)
                    UpdateSnapshot();
                return;
            }

            var dashSegment = new DashSegment(segment, () => _registry.Release(length));
            var flushAlignedAudio = false;
            if (dashSegment.Kind == Fmp4SegmentKind.Initialization)
            {
                if (_initSegments.TryGetValue(representationId, out var old) && old is not null)
                    old.Release();
                _initSegments[representationId] = dashSegment;
            }
            else
            {
                if (!_windows.TryGetValue(representationId, out var window))
                {
                    dashSegment.Release();
                    return;
                }

                window.Enqueue(dashSegment);
                var seconds = dashSegment.Duration / (double)Math.Max(1u, dashSegment.TimeScale);
                if (seconds > 0)
                    _bandwidth[representationId] = Math.Max(1, (long)Math.Round(dashSegment.Length * 8 / seconds));
                while (window.Count > _config.WindowSegments)
                    window.Dequeue().Release();
                flushAlignedAudio = representationId == DashRepresentationId.Video;
            }

            if (flushAlignedAudio)
            {
                _suppressSnapshotUpdate = true;
                try
                {
                    FlushAlignedAudio();
                }
                finally
                {
                    _suppressSnapshotUpdate = false;
                }
            }

            if (!_suppressSnapshotUpdate)
                UpdateSnapshot();
        }
    }

    private void FlushAlignedAudio()
    {
        foreach (var track in _selectedTracks)
        {
            if (track.MediaType == CoreMediaType.Audio &&
                _writers.TryGetValue(track.Index, out var writer))
            {
                writer.Flush();
            }
        }
    }

    private void UpdateSnapshot()
    {
        var ready = new List<(MediaTrack Track, DashRepresentationId RepId, string Codecs, DashSegment Init, DashSegment[] Segments)>(
            _selectedTracks.Count);
        foreach (var track in _selectedTracks)
        {
            var repId = RepresentationId(track);
            if (!_initSegments.TryGetValue(repId, out var init) || init is null)
                return;
            if (!_windows.TryGetValue(repId, out var window) || window.Count == 0 ||
                (_snapshot is null && window.Count < 2))
                return;

            var codecs = Fmp4CodecInfo.TryGetCodecString(track);
            if (string.IsNullOrEmpty(codecs))
                return;

            ready.Add((track, repId, codecs, init, window.ToArray()));
        }

        var now = DateTimeOffset.UtcNow;
        _availabilityStartTime ??= now - _latestMediaDts;
        var availability = _availabilityStartTime.Value;
        var inputs = new List<DashRepresentationInput>(ready.Count);
        foreach (var (track, repId, codecs, init, segments) in ready)
        {
            var video = track as VideoTrack;
            var audio = track as AudioTrack;
            inputs.Add(new DashRepresentationInput(
                repId.ToId(),
                track.MediaType,
                track.CodecType,
                codecs,
                video?.Width ?? 0,
                video?.Height ?? 0,
                video?.FrameRate ?? 0,
                audio?.SampleRate ?? 0,
                audio?.Channels ?? 0,
                _bandwidth.GetValueOrDefault(repId, 1),
                (uint)Math.Max(1, track.TimebaseDen),
                init,
                segments));
        }

        var snapshot = new DashPresentationSnapshot(
            _presentationId, availability, now, _config, inputs);
        Volatile.Write(ref _snapshot, snapshot);
        _readyTcs.TrySetResult(snapshot);
    }

    private void ReleaseSegments()
    {
        foreach (var init in _initSegments.Values)
            init?.Release();
        _initSegments.Clear();

        foreach (var window in _windows.Values)
        {
            while (window.Count > 0)
                window.Dequeue().Release();
        }
        _windows.Clear();
        _bandwidth.Clear();
    }

    private void ReleaseStartup()
    {
        while (_startup.TryDequeue(out var item))
        {
            _startupBytes -= item.Packet.DataLength;
            item.Packet.ReleaseReference();
        }
        _startupBytes = 0;
    }

    protected override void OnClosed()
    {
        List<DashSegment> toRelease = new();
        lock (_gate)
        {
            if (Interlocked.Exchange(ref _closed, 1) != 0)
                return;
            _restarting = true;
            try
            {
                foreach (var writer in _writers.Values)
                {
                    try { writer.Dispose(); } catch { }
                }
                _writers.Clear();
                ReleaseStartup();

                foreach (var init in _initSegments.Values)
                {
                    if (init is not null)
                        toRelease.Add(init);
                }
                _initSegments.Clear();
                foreach (var window in _windows.Values)
                {
                    while (window.Count > 0)
                        toRelease.Add(window.Dequeue());
                }
                _windows.Clear();
                _bandwidth.Clear();
                _snapshot = null;
                _readyTcs.TrySetResult(null);
            }
            finally
            {
                _restarting = false;
            }
        }

        foreach (var segment in toRelease)
            segment.Release();
        _clients.CloseAll();
        Closed?.Invoke();
    }

    private static bool IsKeyFrame(MediaTrack track, PooledMediaPacket packet) =>
        packet.IsKeyPacket ||
        Fmp4CodecInfo.IsRandomAccess(track, packet.DataMemory);

    private static TimeSpan Dts(PooledMediaPacket packet) =>
        packet.DecodeTimestamp ?? packet.Timestamp;

    private static DashRepresentationId RepresentationId(MediaTrack track) =>
        track.MediaType == CoreMediaType.Video
            ? DashRepresentationId.Video
            : DashRepresentationId.Audio;

    private static TaskCompletionSource<DashPresentationSnapshot?> NewReadyTcs() =>
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static string NewPresentationId() =>
        Guid.NewGuid().ToString("N")[..12];
}
