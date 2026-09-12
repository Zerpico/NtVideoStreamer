using FluentAssertions;
using NtStreamer.Frontend.Shared.Helpers;
using NtStreamer.SDK.Models.Responses;

namespace FrontendShared.Tests;

/// <summary>
/// Выбор варианта для браузера: container-aware codec-хинты (в WebM VP9 — это "vp9",
/// а не "vp09.*") и порядок по покрытию треков (видео+аудио важнее видео-only).
/// </summary>
public class PlaybackCandidateSelectorTests
{
    private static PlaybackOptionResponse Webm(params PlaybackTrackResponse[] tracks) => new()
    {
        Id = "mse-webm",
        Transport = "ws",
        Container = "webm",
        Path = "/mse/webm/ch",
        Tracks = tracks,
    };

    private static PlaybackOptionResponse Fmp4(params PlaybackTrackResponse[] tracks) => new()
    {
        Id = "mse-fmp4",
        Transport = "ws",
        Container = "fmp4",
        Path = "/mse/fmp4/ch",
        Tracks = tracks,
    };

    private static PlaybackTrackResponse Video(int index, string codec) =>
        new() { Index = index, MediaType = "video", CodecType = codec };

    private static PlaybackTrackResponse Audio(int index, string codec) =>
        new() { Index = index, MediaType = "audio", CodecType = codec };

    [Fact]
    public void Webm_Vp9_UsesVp9CodecString_NotIsobmffVp09()
    {
        var candidates = PlaybackCandidateSelector.Build(new[]
        {
            Webm(Video(0, "VP9"), Audio(1, "OPUS")),
        });

        var full = candidates[0];
        full.TrackIndices.Should().Equal(0, 1);
        full.MimeHint.Should().Be("video/webm; codecs=\"vp9,opus\"");
    }

    [Fact]
    public void VideoOnlyCandidate_ReportsNoAudio()
    {
        var candidates = PlaybackCandidateSelector.Build(new[]
        {
            Webm(Video(0, "VP9"), Audio(1, "OPUS")),
        });

        var videoOnly = candidates.Single(c => c.MimeHint == "video/webm; codecs=\"vp9\"");
        videoOnly.HasVideo.Should().BeTrue();
        videoOnly.HasAudio.Should().BeFalse();
    }

    [Fact]
    public void CoverageOrdering_PrefersVideoPlusAudio_AcrossContainers()
    {
        // WebM can only carry the VP9 video; fMP4 (Chrome) can carry VP9 + AAC together.
        // The full fMP4 candidate must be tried before the WebM video-only one.
        var candidates = PlaybackCandidateSelector.Build(new[]
        {
            Webm(Video(0, "VP9")),
            Fmp4(Video(0, "VP9"), Audio(1, "AAC")),
        });

        candidates[0].MimeHint.Should().Be("video/mp4; codecs=\"vp09.00.10.08,mp4a.40.2\"");
        candidates[0].HasVideo.Should().BeTrue();
        candidates[0].HasAudio.Should().BeTrue();
    }

    [Fact]
    public void NonWebSocketOptions_AreIgnored()
    {
        var rtsp = new PlaybackOptionResponse { Id = "rtsp", Transport = "rtsp", Container = null, Path = "/ch" };

        PlaybackCandidateSelector.Build(new[] { rtsp }).Should().BeEmpty();
    }
}
