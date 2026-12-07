using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NtStreamer.Application.Realtime;
using NtStreamer.Application.Services;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Configuration;
using NtStreamer.Core.Models;
using NtStreamer.Telemetry.Configuration;
using NtStreamer.Telemetry.Metrics;
using Xunit;

namespace NtStreamer.Core.Tests;

/// <summary>
/// Жизненный цикл канала вокруг attach/detach продьюсера. Главный сценарий -
/// включить -> выключить -> снова включить: канал одноразовый по трекам
/// (<c>InitializeTracks</c> кидает на повторный вызов), поэтому detach ОБЯЗАН убрать его
/// из реестра, иначе повторный enable падает. Подписчики (RTSP/MSE) при этом не
/// должны удерживать канал живым - их соединения рвутся вместе с каналом.
/// </summary>
public class ProducerRegistryTests
{
    [Fact]
    public void StaleSubscriberCannotUnsubscribeReplacementWithSameId()
    {
        var sink = new MetricsSink(new StaticOptionsMonitor<TelemetryConfig>(new TelemetryConfig()));
        using var channel = new MediaChannel("replacement", new CommonConfig(), sink);
        channel.InitializeTracks(new MediaTrack[] { new FakeVideoTrack { Index = 0, TrackId = "v0" } });
        var old = new FakeSubscriber("same");
        var replacement = new FakeSubscriber("same");
        channel.Subscribe(old);
        channel.Unsubscribe(old);
        channel.Subscribe(replacement);

        channel.Unsubscribe(old);

        Assert.Equal(1, channel.SubscriberCount);
    }

    [Theory]
    [InlineData(0, 1024)]
    [InlineData(16, 0)]
    public void ChannelRejectsInvalidJournalLimits(int packets, long bytes)
    {
        var sink = new MetricsSink(new StaticOptionsMonitor<TelemetryConfig>(new TelemetryConfig()));
        Assert.Throws<ArgumentOutOfRangeException>(() => new MediaChannel("invalid",
            new CommonConfig { JournalMaxPackets = packets, JournalMaxBytes = bytes }, sink));
    }

    [Fact]
    public async Task ChannelSubscriptionRacingDisposeDoesNotLeaveRegisteredSubscribers()
    {
        for (var i = 0; i < 100; i++)
        {
            var sink = new MetricsSink(new StaticOptionsMonitor<TelemetryConfig>(new TelemetryConfig()));
            var channel = new MediaChannel("subscribe-race", new CommonConfig(), sink);
            channel.InitializeTracks(new MediaTrack[] { new FakeVideoTrack { Index = 0, TrackId = "v0" } });
            var subscriber = new FakeSubscriber("reader");
            var subscribe = Task.Run(() =>
            {
                try
                {
                    channel.Subscribe(subscriber);
                }
                catch (ObjectDisposedException)
                {
                }
            });

            await Task.WhenAll(subscribe, Task.Run(channel.Dispose)).WaitAsync(TimeSpan.FromSeconds(5));

            Assert.Equal(0, channel.SubscriberCount);
            subscriber.Dispose();
        }
    }

    [Fact]
    public async Task ChannelPublicationRacingDisposeReleasesAllPackets()
    {
        var sink = new MetricsSink(new StaticOptionsMonitor<TelemetryConfig>(new TelemetryConfig()));
        var channel = new MediaChannel("race", new CommonConfig(), sink);
        channel.InitializeTracks(new MediaTrack[] { new FakeVideoTrack { Index = 0, TrackId = "v0" } });
        var packets = new PooledMediaPacket[500];
        var producer = Task.Run(() =>
        {
            for (var i = 0; i < packets.Length; i++)
            {
                var packet = PooledMediaPacket.Create(new byte[] { 1 }, CodecType.H264,
                    0, TimeSpan.FromMilliseconds(i), true);
                packets[i] = packet;
                channel.Publish(packet);
            }
        });
        var close = Task.Run(channel.Dispose);

        await Task.WhenAll(producer, close).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.All(packets, packet => Assert.True(packet.IsDisposed));
        Assert.Equal(0, channel.SubscriberCount);
    }

    private static (ChannelRegistryService Channels, ProducerRegistryService Producers) CreateRegistries()
    {
        var metricsSink = new MetricsSink(new StaticOptionsMonitor<TelemetryConfig>(new TelemetryConfig()));
        var changes = new ChannelChangeBus(
            Options.Create(new RealtimeConfig()),
            NullLogger<ChannelChangeBus>.Instance);
        var channels = new ChannelRegistryService(
            Options.Create(new CommonConfig()),
            metricsSink,
            changes,
            NullLoggerFactory.Instance);
        var producers = new ProducerRegistryService(channels, NullLogger<ProducerRegistryService>.Instance);
        producers.StartAsync(CancellationToken.None).GetAwaiter().GetResult();
        return (channels, producers);
    }

    [Fact]
    public async Task Detach_WithoutSubscribers_RemovesChannel()
    {
        var (channels, producers) = CreateRegistries();
        var producer = new FakeProducer("ch1");

        await producers.AttachProducerAsync(producer, CancellationToken.None);
        await producers.DetachProducerAsync(producer, CancellationToken.None);

        Assert.Null(channels.TryGetChannel("ch1"));
    }

    /// <summary>
    /// Регрессия: канал с живым подписчиком переживал detach вместе с уже
    /// инициализированными треками, и следующий attach падал с
    /// "Channel 'chX' already has tracks initialized".
    /// </summary>
    [Fact]
    public async Task Reattach_AfterDetachWithSubscriber_Succeeds()
    {
        var (channels, producers) = CreateRegistries();
        var first = new FakeProducer("ch3");

        var channel = await producers.AttachProducerAsync(first, CancellationToken.None);
        var subscriber = new FakeSubscriber("viewer-1");
        channel.Subscribe(subscriber);

        await producers.DetachProducerAsync(first, CancellationToken.None);

        // Канал выключен - его не должно быть видно ни через реестр, ни у подписчика.
        Assert.Null(channels.TryGetChannel("ch3"));
        Assert.True(subscriber.Disposed, "Подписчик выключенного канала должен быть отключён");

        var second = new FakeProducer("ch3");
        var reattached = await producers.AttachProducerAsync(second, CancellationToken.None);

        Assert.NotSame(channel, reattached);
        Assert.Single(reattached.Tracks);
        Assert.NotNull(channels.TryGetChannel("ch3"));
    }

    [Fact]
    public async Task Detach_RaisesChannelRemoved_EvenWithSubscribers()
    {
        var (channels, producers) = CreateRegistries();
        var producer = new FakeProducer("ch4");

        var removed = new List<string>();
        ((IChannelRegistry)channels).ChannelRemoved += removed.Add;

        var channel = await producers.AttachProducerAsync(producer, CancellationToken.None);
        channel.Subscribe(new FakeSubscriber("viewer-1"));
        await producers.DetachProducerAsync(producer, CancellationToken.None);

        Assert.Equal(new[] { "ch4" }, removed);
    }

    /// <summary>
    /// Упавший StartAsync оставлял канал с уже проинициализированными треками, и следующая
    /// попытка включить тот же путь падала по остаткам предыдущей.
    /// </summary>
    [Fact]
    public async Task Attach_AfterFailedStart_LeavesNoChannelBehind()
    {
        var (channels, producers) = CreateRegistries();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            producers.AttachProducerAsync(new FakeProducer("ch7") { FailOnStart = true }, CancellationToken.None));

        Assert.Null(channels.TryGetChannel("ch7"));

        var channel = await producers.AttachProducerAsync(new FakeProducer("ch7"), CancellationToken.None);
        Assert.Single(channel.Tracks);
    }

    /// <summary>
    /// Ожидание продьюсера на выключенном пути не должно материализовать канал в реестре:
    /// иначе <c>TryGetChannel</c> начнёт отдавать пустой "фантом" выключенного канала.
    /// </summary>
    [Fact]
    public async Task WaitForProducer_OnUnknownPath_DoesNotCreateChannel()
    {
        var (channels, _) = CreateRegistries();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ((IChannelRegistry)channels).WaitForProducerAsync("ch5", TimeSpan.FromMilliseconds(50), CancellationToken.None));

        Assert.Null(channels.TryGetChannel("ch5"));
    }

    [Fact]
    public async Task WaitForProducer_CompletesWhenProducerAttaches()
    {
        var (channels, producers) = CreateRegistries();

        var waiting = ((IChannelRegistry)channels).WaitForProducerAsync(
            "ch6", TimeSpan.FromSeconds(5), CancellationToken.None);

        await producers.AttachProducerAsync(new FakeProducer("ch6"), CancellationToken.None);

        var channel = await waiting;
        Assert.Equal("ch6", channel.Path);
        Assert.Single(channel.Tracks);
    }

    /// <summary>
    /// Источник, который при старте ещё не знает треков (устройство подключается):
    /// канал есть, но пустой, и ожидающий зритель дожидается объявления треков.
    /// </summary>
    [Fact]
    public async Task WaitForProducer_WaitsUntilProducerDeclaresTracks()
    {
        var (channels, producers) = CreateRegistries();
        var producer = new FakeProducer("ch8") { DeclareOnStart = false };

        await producers.AttachProducerAsync(producer, CancellationToken.None);
        var waiting = ((IChannelRegistry)channels).WaitForProducerAsync(
            "ch8", TimeSpan.FromSeconds(5), CancellationToken.None);

        Assert.Empty(channels.TryGetChannel("ch8")!.Tracks);
        Assert.False(waiting.IsCompleted);

        producer.DeclareTracks();

        var channel = await waiting;
        Assert.Single(channel.Tracks);
    }

    private sealed class FakeProducer : IMediaProducer
    {
        private IPublishingChannel? _channel;

        public FakeProducer(string path) => Path = path;

        public string Path { get; }
        public bool FailOnStart { get; init; }
        public bool DeclareOnStart { get; init; } = true;

        public Task StartAsync(IPublishingChannel channel, CancellationToken cancellationToken)
        {
            _channel = channel;
            if (DeclareOnStart)
                DeclareTracks();
            return FailOnStart
                ? Task.FromException(new InvalidOperationException("start failed"))
                : Task.CompletedTask;
        }

        public void DeclareTracks() =>
            _channel!.InitializeTracks(new MediaTrack[] { new FakeVideoTrack { Index = 0, TrackId = "video" } });

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class FakeVideoTrack : VideoTrack
    {
        public override CodecType CodecType => CodecType.H264;
        public override string SdpCodecName => "H264";
        public override bool IsConfigReady => true;
        public override string BuildSdpMediaSection(int rtpPayloadType) => string.Empty;
    }

    private sealed class FakeSubscriber : IMediaSubscriber
    {
        public FakeSubscriber(string id) => SubscriberId = id;

        public string SubscriberId { get; }
        public string ConnectionId => string.Empty;
        public long DroppedPackets => 0;
        public bool Disposed { get; private set; }
        public IReadOnlyCollection<int> SubscribedTrackIndices { get; } = new[] { 0 };

        private IMediaPacketReader? _reader;
        public void StartReading(IMediaPacketReader reader) => _reader = reader;
        public void Dispose()
        {
            Disposed = true;
            _reader?.Dispose();
        }
    }

    /// <summary>Минимальный IOptionsMonitor с фиксированным значением - для тестов без конфиг-инфраструктуры.</summary>
    private sealed class StaticOptionsMonitor<T> : IOptionsMonitor<T>
    {
        public StaticOptionsMonitor(T value) => CurrentValue = value;
        public T CurrentValue { get; }
        public T Get(string? name) => CurrentValue;
        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }
}
