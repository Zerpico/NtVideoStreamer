using System.Diagnostics;
using System.Threading.Channels;
using System.Diagnostics.Metrics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Abstractions.Telemetry;
using NtStreamer.Core.Models;
using NtStreamer.Core.Models.Telemetry;

namespace NtStreamer.Application.Services;

/// <summary>
/// Serializes replay/live handoff and distributes borrowed journal packets.
/// Consumer work never runs in the dispatcher pump.
/// </summary>
internal sealed class MediaPacketDispatcher : IDisposable
{
    // Shared across channels. A permit covers one bounded batch, never data waits.
    private static readonly SemaphoreSlim ExecutionBudget = new(Math.Max(1, Environment.ProcessorCount / 2));
    private static readonly Meter DeliveryMeter = new("NtStreamer.MediaDelivery");
    private static readonly Counter<long> QueueOverruns = DeliveryMeter.CreateCounter<long>("ntstreamer.delivery.queue.overruns");
    private static readonly Counter<long> PumpFailures = DeliveryMeter.CreateCounter<long>("ntstreamer.delivery.pump.failures");
    private readonly object _sync = new();
    private readonly MediaPacketJournal _journal;
    private readonly int[] _tracks;
    private readonly List<DeliveryReader> _readers = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _resume = new(0, 1);
    private MediaPacketJournal.Cursor? _cursor;
    private Task? _pump;
    private bool _disposed;
    private bool _terminated;
    private readonly ILogger _logger;
    private readonly IMetricsSink? _metricsSink;
    private readonly string _channel;

    public MediaPacketDispatcher(MediaPacketJournal journal, IEnumerable<int> tracks, ILogger? logger = null,
        IMetricsSink? metricsSink = null, string channel = "")
    {
        _logger = logger ?? NullLogger.Instance;
        _journal = journal;
        _tracks = tracks.ToArray();
        _metricsSink = metricsSink;
        _channel = channel;
    }

    internal Task Completion => _pump ?? Task.CompletedTask;

    internal bool HasJournalCursor
    {
        get
        {
            lock (_sync)
            {
                return _cursor is not null;
            }
        }
    }

    private void ReleaseIdleCursor()
    {
        if (_readers.Count != 0)
            return;

        _cursor?.Dispose();
        _cursor = null;
    }

    public IMediaPacketReader Attach(IEnumerable<int> tracks, int capacity, long maxBytes = 32L * 1024 * 1024,
        MediaSubscriberStartupMode startupMode = MediaSubscriberStartupMode.LatestKeyFrame)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxBytes);
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_terminated)
                throw new InvalidOperationException("Dispatcher has stopped after journal termination.");

            var selectedTracks = tracks.ToArray();
            using var replay = _journal.Attach(selectedTracks, startupMode);
            var reader = new DeliveryReader(this, selectedTracks, capacity, maxBytes);
            while (true)
            {
                var result = replay.TryRead(out var packet);
                if (result == MediaPacketReadResult.Empty)
                    break;

                if (result != MediaPacketReadResult.Packet)
                {
                    reader.Close(result);
                    return reader;
                }

                if (!reader.Enqueue(packet!))
                    return reader;
            }

            reader.LiveStart = replay.Position;
            foreach (var track in replay.WaitingForKeyFrame)
            {
                reader.Waiting.Add(track);
            }

            _readers.Add(reader);
            if (_cursor is null)
            {
                _cursor = _journal.Attach(_tracks);
                _cursor.Position = replay.Position;
                // Per-consumer replay establishes its own keyframe gates.
                _cursor.WaitingForKeyFrame.Clear();
                foreach (var track in _tracks)
                {
                    _cursor.Starts[track] = 0;
                }

                if (_pump is null)
                    _pump = Task.Run(PumpAsync);
                else if (_resume.CurrentCount == 0)
                    _resume.Release();
            }

            return reader;
        }
    }

    private async Task PumpAsync()
    {
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                var empty = false;
                var idle = false;
                MediaPacketJournal.Cursor? cursor;
                await ExecutionBudget.WaitAsync(_stop.Token).ConfigureAwait(false);
                try
                {
                    lock (_sync)
                    {
                        if (_readers.Count == 0)
                        {
                            ReleaseIdleCursor();
                            idle = true;
                        }

                        cursor = _cursor;
                        for (var i = 0; !idle && i < 64; i++)
                        {
                            var position = _cursor!.Position;
                            var result = _cursor.TryRead(out var packet);
                            if (result == MediaPacketReadResult.Empty)
                            {
                                empty = true;
                                break;
                            }

                            if (result != MediaPacketReadResult.Packet)
                            {
                                _terminated = true;
                                for (var readerIndex = _readers.Count - 1; readerIndex >= 0; readerIndex--)
                                {
                                    var reader = _readers[readerIndex];
                                    reader.Close(result);
                                }

                                return;
                            }

                            var fanoutStart = Stopwatch.GetTimestamp();
                            var trackIndex = packet!.StreamIndex;
                            var delivered = 0;
                            try
                            {
                                for (var readerIndex = _readers.Count - 1; readerIndex >= 0; readerIndex--)
                                {
                                    var reader = _readers[readerIndex];
                                    if (position < reader.LiveStart || !reader.Tracks.Contains(packet.StreamIndex))
                                        continue;

                                    if (reader.Waiting.Contains(packet.StreamIndex))
                                    {
                                        if (!packet.IsKeyPacket)
                                            continue;

                                        reader.Waiting.Remove(packet.StreamIndex);
                                    }

                                    packet.AddReference();
                                    if (!reader.Enqueue(packet))
                                        _readers.RemoveAt(readerIndex);
                                    else
                                        delivered++;
                                }
                            }
                            finally
                            {
                                packet!.ReleaseReference();
                            }

                            // Раздача никому - не мера: подписчиков на этом треке нет.
                            if (delivered > 0)
                            {
                                _metricsSink?.Record(new ChannelFanoutMetric
                                {
                                    Channel = _channel,
                                    TrackIndex = trackIndex,
                                    TimestampTicks = fanoutStart,
                                    Subscribers = delivered,
                                    DurationTicks = Stopwatch.GetTimestamp() - fanoutStart
                                });
                            }
                        }

                        ReleaseIdleCursor();
                    }
                }
                finally
                {
                    ExecutionBudget.Release();
                }

                if (idle)
                    await _resume.WaitAsync(_stop.Token).ConfigureAwait(false);
                else if (empty)
                    await cursor!.WaitForDataAsync(_stop.Token).ConfigureAwait(false);
                else
                    await Task.Yield();
            }
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            PumpFailures.Add(1);
            _logger.LogError(exception, "Media packet dispatcher pump failed");
            throw;
        }
        finally
        {
            lock (_sync)
            {
                _terminated = true;
                foreach (var reader in _readers)
                {
                    reader.Close(MediaPacketReadResult.Closed);
                }

                _readers.Clear();
            }

            _cursor?.Dispose();
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
                return;

            _disposed = true;
            _stop.Cancel();
            foreach (var reader in _readers)
            {
                reader.Close(MediaPacketReadResult.Closed);
            }

            _readers.Clear();
            if (_pump is null)
            {
                _stop.Dispose();
                _resume.Dispose();
            }
            else
                _ = _pump.ContinueWith(task =>
                {
                    _ = task.Exception;
                    _stop.Dispose();
                    _resume.Dispose();
                }, TaskScheduler.Default);
        }
    }

    private sealed class DeliveryReader : IMediaPacketReader
    {
        private readonly object _queueLock = new();
        private readonly MediaPacketDispatcher _owner;
        private readonly Channel<PooledMediaPacket> _queue;
        private MediaPacketReadResult _terminal = MediaPacketReadResult.Empty;
        private readonly long _maxBytes;
        private long _queuedBytes;
        private long _droppedPackets;
        public readonly HashSet<int> Tracks;
        public readonly HashSet<int> Waiting = new();
        public long LiveStart;

        public long DroppedPackets => Interlocked.Read(ref _droppedPackets);

        public DeliveryReader(MediaPacketDispatcher owner, IEnumerable<int> tracks, int capacity, long maxBytes)
        {
            _maxBytes = maxBytes;
            _owner = owner;
            Tracks = new HashSet<int>(tracks);
            _queue = Channel.CreateBounded<PooledMediaPacket>(new BoundedChannelOptions(capacity)
            {
                FullMode = BoundedChannelFullMode.Wait,
                AllowSynchronousContinuations = false
            });
        }

        public bool Enqueue(PooledMediaPacket packet)
        {
            lock (_queueLock)
            {
                if (_terminal == MediaPacketReadResult.Empty && packet.AllocatedSize <= _maxBytes - _queuedBytes && _queue.Writer.TryWrite(packet))
                {
                    _queuedBytes += packet.AllocatedSize;
                    return true;
                }

                Interlocked.Increment(ref _droppedPackets);
                packet.ReleaseReference();
                Close(MediaPacketReadResult.Overrun);
                return false;
            }
        }

        public void Close(MediaPacketReadResult result)
        {
            lock (_queueLock)
            {
                if (_terminal != MediaPacketReadResult.Empty)
                    return;

                _terminal = result;
                var discarded = 0;
                while (_queue.Reader.TryRead(out var packet))
                {
                    packet.ReleaseReference();
                    discarded++;
                }
                _queuedBytes = 0;

                // Терять данные при штатной остановке - не потеря подписчика: считаем только Overrun.
                if (result == MediaPacketReadResult.Overrun)
                {
                    Interlocked.Add(ref _droppedPackets, discarded);
                    QueueOverruns.Add(1);
                }

                _queue.Writer.TryComplete();
            }
        }

        public MediaPacketReadResult TryRead(out PooledMediaPacket? packet)
        {
            lock (_queueLock)
            {
                if (_queue.Reader.TryRead(out packet))
                {
                    _queuedBytes -= packet.AllocatedSize;
                    return MediaPacketReadResult.Packet;
                }

                return _terminal;
            }
        }

        public async ValueTask WaitForDataAsync(CancellationToken cancellationToken = default)
            => await _queue.Reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false);

        public void Dispose()
        {
            lock (_owner._sync)
            {
                Close(MediaPacketReadResult.Closed);
                _owner._readers.Remove(this);
                _owner.ReleaseIdleCursor();
            }
        }
    }
}
