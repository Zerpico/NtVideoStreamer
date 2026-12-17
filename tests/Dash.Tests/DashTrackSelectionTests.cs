using FluentAssertions;
using NtStreamer.Core.Models;
using NtStreamer.Core.Models.Delivery;
using NtStreamer.Delivery.Dash;

namespace Dash.Tests;

public sealed class DashTrackSelectionTests
{
    [Fact]
    public void DeliveryProvider_ExposesDashHttpPathAndSelectedTracks()
    {
        var provider = new DashDeliveryProvider();
        var channel = new FakeDashChannel("cam/one",
            new FakeVideoTrack(CodecType.H264) { Index = 0, TrackId = "v0" },
            new FakeAudioTrack(CodecType.AAC) { Index = 1, TrackId = "a1" });

        provider.Id.Should().Be("dash");
        provider.Transport.Should().Be(StreamTransport.Http);
        provider.Container.Should().Be(StreamContainer.Fmp4);
        provider.SelectTracks(channel).Select(track => track.Index).Should().Equal(0, 1);
        provider.BuildPath("cam/one").Should().Be("/dash/cam%2Fone/manifest.mpd");
    }

    [Fact]
    public void Select_ReturnsFirstSupportedVideoAndAudio()
    {
        var tracks = new MediaTrack[]
        {
            new FakeVideoTrack(CodecType.MJPEG) { Index = 0, TrackId = "mjpeg" },
            new FakeVideoTrack(CodecType.H264) { Index = 1, TrackId = "h264" },
            new FakeVideoTrack(CodecType.HEVC) { Index = 2, TrackId = "hevc" },
            new FakeAudioTrack(CodecType.PCM_ALAW) { Index = 3, TrackId = "alaw" },
            new FakeAudioTrack(CodecType.AAC) { Index = 4, TrackId = "aac" },
            new FakeAudioTrack(CodecType.OPUS) { Index = 5, TrackId = "opus" }
        };

        var selected = DashTrackSelection.Select(tracks);

        selected.Select(track => track.Index).Should().Equal(1, 4);
    }

    [Fact]
    public void Select_KeepsAudioOnlyAndRejectsUnsupportedOnly()
    {
        var audio = new MediaTrack[]
        {
            new FakeAudioTrack(CodecType.OPUS) { Index = 0, TrackId = "opus" }
        };
        var unsupported = new MediaTrack[]
        {
            new FakeVideoTrack(CodecType.MJPEG) { Index = 0, TrackId = "mjpeg" }
        };

        DashTrackSelection.Select(audio).Select(track => track.Index).Should().Equal(0);
        DashTrackSelection.Select(unsupported).Should().BeEmpty();
    }

    private sealed class FakeVideoTrack(CodecType codec) : VideoTrack
    {
        public override CodecType CodecType => codec;
        public override string SdpCodecName => codec.ToString();
        public override bool IsConfigReady => true;
        public override string BuildSdpMediaSection(int rtpPayloadType) => string.Empty;
    }

    private sealed class FakeAudioTrack(CodecType codec) : AudioTrack
    {
        public override CodecType CodecType => codec;
        public override string SdpCodecName => codec.ToString();
        public override bool IsConfigReady => true;
        public override string BuildSdpMediaSection(int rtpPayloadType) => string.Empty;
    }
}
