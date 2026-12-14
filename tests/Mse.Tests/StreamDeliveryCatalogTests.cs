using FluentAssertions;
using Microsoft.Extensions.Options;
using Mse.Tests.TestDoubles;
using NtStreamer.Application.Delivery;
using NtStreamer.Codec.Media;
using NtStreamer.Codec.Muxer.Fmp4;
using NtStreamer.Core.Configuration;
using NtStreamer.Core.Models;
using NtStreamer.Core.Models.Delivery;

namespace Mse.Tests;

/// <summary>
/// Каталог доставки: какие треки с индексами/кодеками отдаёт контейнер и как выбранный
/// клиентом набор сужает фактический набор для муксера.
/// </summary>
public class StreamDeliveryCatalogTests
{
    private static StreamDeliveryCatalog Catalog() =>
        new(new[] { new Fmp4MuxerFactory(Options.Create(new MuxerConfig())) });

    private static FakeMediaChannel Channel() => new("ch0",
        new FakeH264VideoTrack(null, null) { Index = 0, TrackId = "v0" },
        new OpusTrack { Index = 1, TrackId = "a1" });

    [Fact]
    public void GetOptionsFor_ExposesDeliverableTracksWithIndices()
    {
        var option = Catalog().GetOptionsFor(Channel()).Single();

        option.Container.Should().Be(StreamContainer.Fmp4);
        option.Tracks.Select(t => t.Index).Should().Equal(0, 1);
        option.Tracks[0].MediaType.Should().Be(MediaType.Video);
        option.Tracks[1].MediaType.Should().Be(MediaType.Audio);
    }

    [Fact]
    public void Classify_NullSelection_DeliversAllSupportedTracks()
    {
        var classification = Catalog().Classify(Channel(), StreamContainer.Fmp4);

        classification.Factory.Should().NotBeNull();
        classification.HasDeliverable.Should().BeTrue();
        classification.TrackIndices.Should().Equal(0, 1);
        classification.UnsupportedCodecs.Should().BeEmpty();
    }

    [Fact]
    public void Classify_Selection_NarrowsTrackIndices()
    {
        var classification = Catalog().Classify(
            Channel(), StreamContainer.Fmp4, TrackSelection.FromIndices(new[] { 0 }));

        classification.HasDeliverable.Should().BeTrue();
        classification.TrackIndices.Should().Equal(0);
    }

    [Fact]
    public void Classify_SelectionWithoutDeliverable_ReportsUnsupported()
    {
        // G.711 не доставляется через fMP4 (его несут только RTSP/archive).
        var channel = new FakeMediaChannel("ch0",
            new FakeH264VideoTrack(null, null) { Index = 0, TrackId = "v0" },
            new PcmTrack(CodecType.PCM_ALAW) { Index = 1, TrackId = "a1" });

        var classification = Catalog().Classify(
            channel, StreamContainer.Fmp4, TrackSelection.FromIndices(new[] { 1 }));

        classification.HasDeliverable.Should().BeFalse();
        classification.UnsupportedCodecs.Should().Contain(CodecType.PCM_ALAW);
    }

    [Fact]
    public void RtmpProvider_AdvertisesOnlyFirstVideoAndAudio()
    {
        var channel = new FakeMediaChannel("cam",
            new FakeH264VideoTrack(null, null) { Index = 0, TrackId = "v0" },
            new FakeH264VideoTrack(null, null) { Index = 1, TrackId = "v1" },
            new OpusTrack { Index = 2, TrackId = "a2" },
            new AACTrack { Index = 3, TrackId = "a3" },
            new AACTrack { Index = 4, TrackId = "a4" });

        var option = new StreamDeliveryCatalog(new[] { new RtmpDeliveryProvider() })
            .GetOptionsFor(channel)
            .Single();

        option.Transport.Should().Be(StreamTransport.Rtmp);
        option.Path.Should().Be("/live/cam");
        option.Tracks.Select(t => t.Index).Should().Equal(0, 2);
    }

    [Fact]
    public void RtmpProvider_SelectsEnhancedCodecs()
    {
        var channel = new FakeMediaChannel("cam",
            new H265Track { Index = 0, TrackId = "v0" },
            new OpusTrack { Index = 1, TrackId = "a1" });

        var option = new StreamDeliveryCatalog(new[] { new RtmpDeliveryProvider() })
            .GetOptionsFor(channel)
            .Single();

        option.Tracks.Select(t => t.Index).Should().Equal(0, 1);
    }
}
