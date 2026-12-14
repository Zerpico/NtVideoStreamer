using NtStreamer.Codec.Media;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Models;

namespace Rtmp.Tests.TestDoubles;

internal sealed class LoopbackChannel : IMediaChannel, IDisposable
{
    private readonly List<IMediaSubscriber> _subscribers = new();
    private readonly TestPacketReader? _reader;

    public LoopbackChannel(string path, params MediaTrack[] tracks)
        : this(path, null, tracks)
    {
    }

    private LoopbackChannel(string path, TestPacketReader? reader, params MediaTrack[] tracks)
    {
        Path = path;
        Tracks = tracks;
        _reader = reader;
    }

    public static LoopbackChannel CreateReady(string path)
    {
        var video = new H264Track { Index = 0, TrackId = "v0" };
        video.SetParameterSets([0x67, 0x64, 0x00, 0x1F], [0x68, 0xEE]);
        var audio = new AACTrack { Index = 1, TrackId = "a1" };
        audio.Configure(44100, 2, [0x12, 0x10]);

        var reader = new TestPacketReader();
        reader.Add(PooledMediaPacket.Create([0, 0, 1, 0x65, 1, 2, 3], CodecType.H264, 0, TimeSpan.Zero, true));
        reader.Add(PooledMediaPacket.Create([0, 0, 1, 0x41, 4], CodecType.H264, 0, TimeSpan.FromMilliseconds(40)));
        reader.Add(PooledMediaPacket.Create([0xFF, 0xF1, 0, 0, 0, 0, 0, 1, 2], CodecType.AAC, 1, TimeSpan.Zero));

        return new LoopbackChannel(path, reader, video, audio);
    }

    public string Path { get; }
    public IReadOnlyList<MediaTrack> Tracks { get; }
    public int SubscriberCount => _subscribers.Count;

    public MediaTrack? GetTrackById(string trackId) => Tracks.FirstOrDefault(t => t.TrackId == trackId);

    public MediaTrack? GetTrackByIndex(int index) => Tracks.FirstOrDefault(t => t.Index == index);

    public void Subscribe(IMediaSubscriber subscriber)
    {
        _subscribers.Add(subscriber);
        if (_reader is not null)
            subscriber.StartReading(_reader);
    }

    public void Unsubscribe(IMediaSubscriber subscriber) => _subscribers.Remove(subscriber);

    public void Dispose() => _reader?.Dispose();
}
