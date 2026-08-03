using System.Collections.Concurrent;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Models;
using NtStreamer.Infrastructure.Bitstream;
using NtStreamer.Telemetry.Connection;
using SharpMP4.Builders;
using SharpMP4.Common;
using SharpMP4.Tracks;

namespace NtStreamer.Application.Mse;

public sealed class Fmp4MediaSource : IDisposable
{
    private readonly IMediaChannel _channel;
    private readonly ILogger _logger;
    private readonly IMp4Builder _builder;
    private readonly FragmentedBlobOutput _output;
    private readonly ConcurrentDictionary<string, MseClientSubscriber> _clients = new();
    private readonly object _lock = new();

    private byte[]? _initSegment;
    private readonly CircularBuffer<Fmp4Segment> _segments = new(capacity: 30);
    private readonly HashSet<int> _trackIndices;
    private readonly Dictionary<int, uint> _sharpTrackIds = new();
    private bool _isHasStartedBlock;
    private volatile bool _disposed;
    private long _packetsReceived;
    private long _packetsDropped;
    private long _segmentsGenerated;

    public int ClientCount => _clients.Count;
    public long PacketsReceived => Interlocked.Read(ref _packetsReceived);
    public long PacketsDropped => Interlocked.Read(ref _packetsDropped);
    public long SegmentsGenerated => Interlocked.Read(ref _segmentsGenerated);

    public Fmp4MediaSource(
        IMediaChannel channel,
        int maxFragmentDurationMs = 300,
        int queueCapacity = 512,
        ILogger? logger = null)
    {
        _channel = channel ?? throw new ArgumentNullException(nameof(channel));
        _logger = logger ?? NullLogger.Instance;

        _trackIndices = new HashSet<int>(channel.Tracks.Select(t => t.Index));

        _output = new FragmentedBlobOutput();
        _builder = new FragmentedMp4Builder(_output, (ulong)maxFragmentDurationMs);
        _output.OnFragmentReady += OnSegmentReady;

        InitializeTracks();
    }

    private void InitializeTracks()
    {
        foreach (var track in _channel.Tracks)
        {
            SharpMP4.Tracks.ITrack? sharpTrack = track switch
            {
                VideoTrack when track.CodecType == CodecType.H264 => new H264Track(),
                VideoTrack when track.CodecType == CodecType.HEVC => new H265Track(),
                AudioTrack when track.CodecType == CodecType.AAC => CreateAacTrack((AudioTrack)track),
                _ => null
            };

            if (sharpTrack != null)
            {
                _builder.AddTrack(sharpTrack);
                _sharpTrackIds[track.Index] = sharpTrack.TrackID;
                _logger.LogInformation("Added track {TrackIndex} (codec={Codec}) to fMP4 builder as SharpTrackId={SharpId}",
                    track.Index, track.CodecType, sharpTrack.TrackID);
            }
            else
            {
                _logger.LogWarning("Unsupported codec {Codec} for track {TrackIndex}, skipping",
                    track.CodecType, track.Index);
            }
        }
    }

    private static AACTrack CreateAacTrack(AudioTrack track)
    {
        return new AACTrack((byte)track.Channels, (uint)track.SampleRate, (ushort)track.BitsPerSample);
    }

    public MseClientSubscriber CreateClient(
        string clientId,
        string connectionId,
        System.Net.WebSockets.WebSocket webSocket,
        ConnectionMetrics? connectionMetrics,
        ILogger? logger = null)
    {
        var subscriber = new MseClientSubscriber(
            this,
            _channel,
            clientId,
            connectionId,
            webSocket,
            connectionMetrics,
            _trackIndices,
            logger);

        _clients[clientId] = subscriber;
        _logger.LogInformation("MSE client {ClientId} added (total: {Count})", clientId, _clients.Count);

        // Send init segment if available
        if (_initSegment != null)
        {
            subscriber.OnInitSegment(_initSegment);
        }

        // Send cached segments
        foreach (var segment in _segments)
        {
            subscriber.OnSegment(segment);
        }

        // Subscribe to channel
        _channel.Subscribe(subscriber);

        return subscriber;
    }

    public void RemoveClient(string clientId)
    {
        if (_clients.TryRemove(clientId, out var subscriber))
        {
            _channel.Unsubscribe(subscriber);
            subscriber.Dispose();
            _logger.LogInformation("MSE client {ClientId} removed (total: {Count})", clientId, _clients.Count);
        }
    }

    internal void ProcessPacket(PooledMediaPacket packet)
    {
        if (_disposed)
            return;

        if (!_isHasStartedBlock && !packet.IsKeyPacket)
            return;

        Interlocked.Increment(ref _packetsReceived);

        try
        {
            if (!_sharpTrackIds.TryGetValue(packet.StreamIndex, out var sharpTrackId))
            {
                return;
            }

            var data = packet.DataMemory;
            var nalus = NalUnitReader.ExtractNalus(data);

            _isHasStartedBlock |= packet.IsKeyPacket;

            if (!_isHasStartedBlock)
                return;

            lock (_lock)
            {
                foreach (var nalu in nalus)
                {
                    var naluArray = nalu.ToArray();
                    _builder.ProcessTrackSample(sharpTrackId, naluArray);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to process packet for track {TrackIndex}", packet.StreamIndex);
        }
    }

    private void OnSegmentReady(object? sender, FragmentBlobEventArgs e)
    {
        if (e.SequenceNumber == 0)
        {
            _initSegment = e.Data;
            _logger.LogInformation("Init segment generated: {Size} bytes", e.Data.Length);
        }
        else
        {
            var segment = new Fmp4Segment((uint)e.SequenceNumber, e.Data);
            _segments.Add(segment);
            Interlocked.Increment(ref _segmentsGenerated);

            _logger.LogDebug("Media segment #{Seq} generated: {Size} bytes", e.SequenceNumber, e.Data.Length);

            foreach (var client in _clients.Values)
            {
                try
                {
                    client.OnSegment(segment);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to deliver segment to client {ClientId}", client.ClientId);
                }
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        foreach (var client in _clients.Values)
        {
            _channel.Unsubscribe(client);
            client.Dispose();
        }
        _clients.Clear();

        _logger.LogInformation("Fmp4MediaSource disposed. Packets: {Packets}, Dropped: {Dropped}, Segments: {Segments}",
            PacketsReceived, PacketsDropped, SegmentsGenerated);
    }
}

public record struct Fmp4Segment(uint SequenceNumber, byte[] Data);

internal class Fmp4Output : IMp4Output
{
    private readonly Action<uint, byte[]> _onSegmentReady;
    private MemoryStream? _currentStream;

    public Fmp4Output(Action<uint, byte[]> onSegmentReady)
    {
        _onSegmentReady = onSegmentReady;
    }

    public IMp4Logger Logger { get; set; } = new DefaultMp4Logger();

    public Stream GetStream(uint sequenceNumber)
    {
        _currentStream = new MemoryStream();
        return _currentStream;
    }

    public void Flush(Stream stream, uint sequenceNumber)
    {
        if (stream is MemoryStream ms)
        {
            var data = ms.ToArray();
            _onSegmentReady(sequenceNumber, data);
        }
    }
}

internal class CircularBuffer<T> : IEnumerable<T>
{
    private readonly T[] _buffer;
    private int _head;
    private int _count;
    private readonly object _lock = new();

    public CircularBuffer(int capacity)
    {
        _buffer = new T[capacity];
    }

    public void Add(T item)
    {
        lock (_lock)
        {
            _buffer[_head] = item;
            _head = (_head + 1) % _buffer.Length;
            if (_count < _buffer.Length)
                _count++;
        }
    }

    public IEnumerator<T> GetEnumerator()
    {
        lock (_lock)
        {
            var start = _count < _buffer.Length ? 0 : _head;
            for (int i = 0; i < _count; i++)
            {
                yield return _buffer[(start + i) % _buffer.Length];
            }
        }
    }

    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}
