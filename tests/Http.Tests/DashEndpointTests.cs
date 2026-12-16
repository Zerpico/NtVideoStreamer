using System.Net;
using System.Threading.Channels;
using System.Xml.Linq;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NtStreamer.Codec.Media;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Configuration;
using NtStreamer.Core.Models;
using NtStreamer.Delivery.Dash;
using NtStreamer.Http.Controllers;

namespace Http.Tests;

public sealed class DashEndpointTests
{
    [Fact]
    public async Task ManifestInitAndSegment_AreServedWithCacheHeadersAndStaleUrlsReturn404()
    {
        var packets = LoadPackets("vp9.pkts");
        var track = new Vp9Track { Index = 0, TrackId = "v0" };
        track.TryUpdateFromAccessUnit(packets[0], isKeyFrame: true);
        track.SetDimensions(track.Width, track.Height, 25);
        var channel = new FakeChannel("cam", track);

        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.Configure<MuxerConfig>(options =>
        {
            options.SegmentDurationMs = 1000;
            options.WindowSegments = 3;
            options.IdleTimeoutSeconds = 60;
            options.MaxTotalSegmentBytes = 64L * 1024 * 1024;
            options.MaxActiveStreams = 4;
        });
        builder.Services.AddSingleton<IChannelRegistry>(new FakeRegistry(channel));
        builder.Services.AddSingleton<DashStreamRegistry>();
        builder.Services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
        await using var app = builder.Build();
        app.MapDash();
        await app.StartAsync();

        var client = app.GetTestClient();
        var manifestTask = client.GetAsync("/dash/cam/manifest.mpd");
        var subscribeDeadline = DateTimeOffset.UtcNow.AddSeconds(5);
        while (!channel.HasSubscriber)
        {
            if (DateTimeOffset.UtcNow >= subscribeDeadline)
                throw new TimeoutException("Packager did not subscribe.");
            await Task.Delay(10);
        }
        for (var i = 0; i < 60; i++)
        {
            channel.Publish(PooledMediaPacket.Create(
                packets[i % packets.Length], CodecType.VP9, streamIndex: 0,
                TimeSpan.FromSeconds(i / 25.0), isKeyPacket: i % 25 == 0));
        }
        var manifestResponse = await manifestTask;
        manifestResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        manifestResponse.Content.Headers.ContentType!.MediaType.Should().Be("application/dash+xml");
        manifestResponse.Headers.GetValues("Access-Control-Allow-Origin").Should().ContainSingle("*");
        var manifest = await manifestResponse.Content.ReadAsStringAsync();
        var doc = XDocument.Parse(manifest);
        XNamespace ns = "urn:mpeg:dash:schema:mpd:2011";
        var template = doc.Root!
            .Element(ns + "Period")!.Elements(ns + "AdaptationSet")
            .Select(set => set.Element(ns + "Representation")!.Element(ns + "SegmentTemplate")!)
            .First();
        var initPath = "/dash/cam/" + template.Attribute("initialization")!.Value;
        var mediaTemplate = "/dash/cam/" + template.Attribute("media")!.Value;
        var startNumber = template.Attribute("startNumber")!.Value;
        var mediaPath = mediaTemplate.Replace("$Number$", startNumber);

        var initResponse = await client.GetAsync(initPath);
        initResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        initResponse.Content.Headers.ContentType!.MediaType.Should().Be("video/mp4");
        (await initResponse.Content.ReadAsByteArrayAsync()).Should().NotBeEmpty();

        var segmentResponse = await client.GetAsync(mediaPath);
        segmentResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        segmentResponse.Headers.CacheControl!.ToString().Should().Contain("immutable");
        (await segmentResponse.Content.ReadAsByteArrayAsync()).Should().NotBeEmpty();

        var missingResponse = await client.GetAsync(
            mediaPath.Replace(template.Attribute("initialization")!.Value.Split('/').Last(), "missing"));
        missingResponse.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    private static byte[][] LoadPackets(string fixture)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Data", fixture);
        using var fs = File.OpenRead(path);
        using var br = new BinaryReader(fs);
        var list = new List<byte[]>();
        while (fs.Position < fs.Length)
            list.Add(br.ReadBytes(br.ReadInt32()));
        return list.ToArray();
    }

    private sealed class FakeRegistry(FakeChannel channel) : IChannelRegistry
    {
        public event Action<string>? ChannelRemoved
        {
            add { }
            remove { }
        }

        public IMediaChannel? TryGetChannel(string path) =>
            string.Equals(path, channel.Path, StringComparison.OrdinalIgnoreCase) ? channel : null;

        public Task<IMediaChannel> WaitForProducerAsync(
            string path, TimeSpan timeout, CancellationToken cancellationToken) =>
            TryGetChannel(path) is { } found
                ? Task.FromResult(found)
                : throw new InvalidOperationException("Channel not found.");
    }

    private sealed class FakeChannel : IMediaChannel
    {
        private readonly List<MediaTrack> _tracks;
        private TestReader? _reader;

        public FakeChannel(string path, params MediaTrack[] tracks)
        {
            Path = path;
            _tracks = tracks.ToList();
        }

        public string Path { get; }
        public IReadOnlyList<MediaTrack> Tracks => _tracks;
        public int SubscriberCount => _reader is null ? 0 : 1;
        public bool HasSubscriber => _reader is not null;

        public MediaTrack? GetTrackById(string trackId) =>
            _tracks.FirstOrDefault(track => track.TrackId == trackId);

        public MediaTrack? GetTrackByIndex(int index) =>
            _tracks.FirstOrDefault(track => track.Index == index);

        public void Subscribe(IMediaSubscriber subscriber)
        {
            _reader = new TestReader();
            subscriber.StartReading(_reader);
        }

        public void Unsubscribe(IMediaSubscriber subscriber) => _reader = null;

        public void Publish(PooledMediaPacket packet) => _reader?.Add(packet);
    }

    private sealed class TestReader : IMediaPacketReader
    {
        private readonly Channel<PooledMediaPacket> _packets = Channel.CreateUnbounded<PooledMediaPacket>();
        public void Add(PooledMediaPacket packet) => _packets.Writer.TryWrite(packet);
        public MediaPacketReadResult TryRead(out PooledMediaPacket? packet) =>
            _packets.Reader.TryRead(out packet) ? MediaPacketReadResult.Packet : MediaPacketReadResult.Empty;
        public long DroppedPackets => 0;
        public async ValueTask WaitForDataAsync(CancellationToken cancellationToken = default) =>
            await _packets.Reader.WaitToReadAsync(cancellationToken);
        public void Dispose() => _packets.Writer.TryComplete();
    }
}
