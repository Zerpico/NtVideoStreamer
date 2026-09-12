using FluentAssertions;
using NtStreamer.Frontend.Shared.Helpers;
using NtStreamer.SDK.Models;
using NtStreamer.SDK.Models.Responses;

namespace FrontendShared.Tests;

/// <summary>
/// Выбор варианта для браузера: container-aware codec-хинты (в WebM VP9 — это "vp9",
/// а не "vp09.*") и порядок по покрытию треков (видео+аудио важнее видео-only).
/// </summary>
public class PlaybackCandidateSelectorTests
{
    private static PlaybackOptionResponse Webm(params PlaybackTrackResponse[] tracks) =>
        Option("mse-webm", StreamContainer.Webm, "/mse/webm/ch", tracks);

    private static PlaybackOptionResponse Fmp4(params PlaybackTrackResponse[] tracks) =>
        Option("mse-fmp4", StreamContainer.Fmp4, "/mse/fmp4/ch", tracks);

    // На сервере RFC 6381-хинты считает StreamCodecCatalog и кладёт в Track.CodecHint.
    private static PlaybackOptionResponse Option(string id, StreamContainer container, string path, PlaybackTrackResponse[] tracks)
    {
        foreach (var t in tracks)
            t.CodecHint = Hint(container, t.CodecType);

        return new PlaybackOptionResponse
        {
            Id = id,
            Transport = StreamTransport.Ws,
            Container = container,
            Path = path,
            Tracks = tracks,
        };
    }

    private static string? Hint(StreamContainer container, CodecType codec) => codec switch
    {
        CodecType.VP8 => "vp8",
        CodecType.VP9 => container == StreamContainer.Webm ? "vp9" : "vp09.00.10.08",
        CodecType.OPUS => "opus",
        CodecType.AAC => "mp4a.40.2",
        _ => null,
    };

    private static PlaybackTrackResponse Video(int index, CodecType codec) =>
        new() { Index = index, MediaType = MediaType.Video, CodecType = codec };

    private static PlaybackTrackResponse Audio(int index, CodecType codec) =>
        new() { Index = index, MediaType = MediaType.Audio, CodecType = codec };

    [Fact]
    public void Webm_Vp9_UsesVp9CodecString_NotIsobmffVp09()
    {
        var candidates = PlaybackCandidateSelector.Build(new[]
        {
            Webm(Video(0, CodecType.VP9), Audio(1, CodecType.OPUS)),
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
            Webm(Video(0, CodecType.VP9), Audio(1, CodecType.OPUS)),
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
            Webm(Video(0, CodecType.VP9)),
            Fmp4(Video(0, CodecType.VP9), Audio(1, CodecType.AAC)),
        });

        candidates[0].MimeHint.Should().Be("video/mp4; codecs=\"vp09.00.10.08,mp4a.40.2\"");
        candidates[0].HasVideo.Should().BeTrue();
        candidates[0].HasAudio.Should().BeTrue();
    }

    [Fact]
    public void NonWebSocketOptions_AreIgnored()
    {
        var rtsp = new PlaybackOptionResponse { Id = "rtsp", Transport = StreamTransport.Rtsp, Container = null, Path = "/ch" };

        PlaybackCandidateSelector.Build(new[] { rtsp }).Should().BeEmpty();
    }
}
