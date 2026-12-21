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

namespace NtStreamer.Delivery.Hls;

/// <summary>
/// Один live-упаковщик HLS на канал: мультиплексирует выбранные видео/аудио треки в muxed
/// fMP4-сегменты и публикует неизменяемые master/media playlist-снапшоты.
/// </summary>
public sealed class HlsStreamPackager : MediaSubscriberBase, ISubscriberGroup
{
    private sealed record StartupPacket(int TrackIndex, PooledMediaPacket Packet);

    private const string MainVariantId = "main";
    private const int MaxStartupPackets = 4096;
    private const long MaxStartupBytes = 32L * 1024 * 1024;

    private readonly object _gate = new();
    private readonly HlsStreamRegistry _registry;
    private readonly TtlClientSessionTracker _clients;
    private readonly MuxerConfig _config;
    private readonly TimeSpan _segmentDuration;
    private readonly IReadOnlyList<MediaTrack> _selectedTracks;
    private readonly Dictionary<int, MediaTrack> _tracksByIndex;
    private readonly Dictionary<int, int> _configVersions = new();
    private readonly Queue<StartupPacket> _startup = new();
    private readonly Queue<HlsSegment> _window = new();

    private SegmentedFmp4Muxer? _muxer;
    private HlsSegment? _initSegment;
    private HlsPresentationSnapshot? _snapshot;
    private TaskCompletionSource<HlsPresentationSnapshot?> _readyTcs = NewReadyTcs();
    private string _presentationId = NewPresentationId();
    private TimeSpan? _epoch;
    private long _startupBytes;
    private long _bandwidth = 1;
    private long _lastAccessUtcTicks = DateTimeOffset.UtcNow.UtcDateTime.Ticks;
    private long _sequenceOffset;
    private long _lastHlsNumber;
    private int _discontinuitySequence;
    private bool _timelineStarted;
    private bool _restarting;
    private int _closed;

    public event Action? Closed;

    public string ChannelPath => Channel.Path;
    public bool IsClosed => Volatile.Read(ref _closed) != 0;
    public override MediaSubscriberStartupMode StartupMode => MediaSubscriberStartupMode.Snapshot;
    public DateTimeOffset LastAccessUtc =>
        new(Interlocked.Read(ref _lastAccessUtcTicks), TimeSpan.Zero);
    public HlsPresentationSnapshot? CurrentSnapshot => Volatile.Read(ref _snapshot);

    public HlsStreamPackager(
        IMediaChannel channel,
        IReadOnlyList<MediaTrack> selectedTracks,
        MuxerConfig config,
        HlsStreamRegistry registry,
        ILogger<HlsStreamPackager> logger,
        IMetricsSink? metricsSink = null)
        : base(channel,
            subscriberId: $"hls:{channel.Path}",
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

    public TtlClientSession? TouchClient(
        string? remoteAddress,
        string? userAgent,
        string? remoteEndPoint = null) =>
        IsClosed
            ? null
            : _clients.Touch($"hls:{Channel.Path}", remoteAddress, userAgent, remoteEndPoint);

    public IEnumerable<ISubscriberIdentity> GetMembers() => _clients.Snapshot();

    internal void CleanupClients(DateTimeOffset now) => _clients.Cleanup(now);

    public async Task<HlsPresentationSnapshot?> WaitForReadyAsync(
        TimeSpan timeout, CancellationToken cancellationToken)
    {
        var snapshot = Volatile.Read(ref _snapshot);
        if (snapshot is not null)
            return snapshot;

        TaskCompletionSource<HlsPresentationSnapshot?> ready;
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
                Logger.LogDebug(ex, "HLS track {Track} failed to parse access unit on '{Path}'",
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
                _muxer?.WritePacket(packet);
                return ValueTask.CompletedTask;
            }

            if (_startup.Count >= MaxStartupPackets ||
                _startupBytes + packet.DataLength > MaxStartupBytes)
            {
                Logger.LogWarning(
                    "HLS startup buffer limit exceeded on '{Path}' (packets={Count}, bytes={Bytes}); closing stream",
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
            _muxer = new SegmentedFmp4Muxer(
                _selectedTracks, _segmentDuration, epoch, OnSegment);
        }
        catch
        {
            _muxer?.Dispose();
            _muxer = null;
            throw;
        }

        foreach (var track in _selectedTracks)
            _configVersions[track.Index] = track.ConfigVersion;

        _epoch = epoch;
        _timelineStarted = true;

        while (_startup.TryDequeue(out var item))
        {
            _startupBytes -= item.Packet.DataLength;
            try
            {
                if (Dts(item.Packet) < epoch || item.Packet.DataLength <= 0)
                    continue;
                _muxer.WritePacket(item.Packet);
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
            try { _muxer?.Dispose(); } catch (Exception ex)
            {
                Logger.LogDebug(ex, "HLS muxer dispose failed during restart on '{Path}'", Channel.Path);
            }
            _muxer = null;
            ReleaseStartup();
            ReleaseSegments();
            _snapshot = null;
            _timelineStarted = false;
            _epoch = null;
            _configVersions.Clear();
            _sequenceOffset = Math.Max(_sequenceOffset, _lastHlsNumber);
            _discontinuitySequence++;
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
        while (_window.Count > 0)
        {
            _window.Dequeue().Release();
            if (_registry.TryReserve(length))
                return true;
        }
        return false;
    }

    private void OnSegment(Fmp4Segment segment)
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
                UpdateSnapshot();
                return;
            }

            if (segment.Kind == Fmp4SegmentKind.Initialization)
            {
                var hlsSegment = new HlsSegment(segment, 0, 0, () => _registry.Release(length));
                _initSegment?.Release();
                _initSegment = hlsSegment;
            }
            else
            {
                var number = _sequenceOffset + segment.SequenceNumber;
                var seconds = segment.TimeScale > 0
                    ? segment.Duration / (double)segment.TimeScale
                    : _segmentDuration.TotalSeconds;
                if (!(seconds > 0))
                    seconds = _segmentDuration.TotalSeconds;

                var hlsSegment = new HlsSegment(segment, number, seconds, () => _registry.Release(length));
                _window.Enqueue(hlsSegment);
                _bandwidth = Math.Max(1, (long)Math.Round(length * 8 / seconds));
                _lastHlsNumber = Math.Max(_lastHlsNumber, number);
                while (_window.Count > _config.WindowSegments)
                    _window.Dequeue().Release();
            }

            UpdateSnapshot();
        }
    }

    private void UpdateSnapshot()
    {
        if (_initSegment is null || _window.Count == 0 ||
            (_snapshot is null && _window.Count < 2))
            return;

        var codecs = BuildCodecs();
        if (string.IsNullOrEmpty(codecs))
            return;

        var video = _selectedTracks.OfType<VideoTrack>().FirstOrDefault();
        var variant = new HlsVariantInput(
            MainVariantId,
            video is not null,
            codecs,
            video?.Width ?? 0,
            video?.Height ?? 0,
            video?.FrameRate ?? 0,
            _bandwidth,
            _initSegment,
            _window.ToArray(),
            _discontinuitySequence);

        var snapshot = new HlsPresentationSnapshot(_presentationId, new[] { variant });
        Volatile.Write(ref _snapshot, snapshot);
        _readyTcs.TrySetResult(snapshot);
    }

    private string? BuildCodecs()
    {
        var parts = new List<string>(_selectedTracks.Count);
        foreach (var track in _selectedTracks)
        {
            var codecs = Fmp4CodecInfo.TryGetCodecString(track);
            if (string.IsNullOrEmpty(codecs))
                return null;
            parts.Add(codecs);
        }
        return parts.Count == 0 ? null : string.Join(',', parts);
    }

    private void ReleaseSegments()
    {
        _initSegment?.Release();
        _initSegment = null;
        while (_window.Count > 0)
            _window.Dequeue().Release();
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
        List<HlsSegment> toRelease = new();
        lock (_gate)
        {
            if (Interlocked.Exchange(ref _closed, 1) != 0)
                return;
            _restarting = true;
            try
            {
                try { _muxer?.Dispose(); } catch { }
                _muxer = null;
                ReleaseStartup();
                if (_initSegment is not null)
                {
                    toRelease.Add(_initSegment);
                    _initSegment = null;
                }
                while (_window.Count > 0)
                    toRelease.Add(_window.Dequeue());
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

    private static TaskCompletionSource<HlsPresentationSnapshot?> NewReadyTcs() =>
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static string NewPresentationId() =>
        Guid.NewGuid().ToString("N")[..12];
}
