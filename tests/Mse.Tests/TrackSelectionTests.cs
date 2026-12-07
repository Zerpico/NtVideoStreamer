using FluentAssertions;
using Mse.Tests.TestDoubles;
using NtStreamer.Codec.Media;
using NtStreamer.Core.Models;
using NtStreamer.Core.Models.Delivery;

namespace Mse.Tests;

/// <summary>
/// Нормализация и парсинг набора треков: "1,0" и "0,1" - один и тот же набор (общий муксер),
/// типы раскрываются во все треки типа, неизвестные токены/индексы отвергаются.
/// </summary>
public class TrackSelectionTests
{
    private static IReadOnlyList<MediaTrack> Tracks() => new MediaTrack[]
    {
        new FakeH264VideoTrack(null, null) { Index = 0, TrackId = "v0" },
        new OpusTrack { Index = 1, TrackId = "a1" },
        new OpusTrack { Index = 2, TrackId = "a2" },
    };

    [Fact]
    public void FromIndices_NormalizesOrderAndDuplicates()
    {
        var selection = TrackSelection.FromIndices(new[] { 2, 0, 1, 0, 2 });

        selection.Indices.Should().Equal(0, 1, 2);
        selection.Key.Should().Be("0,1,2");
    }

    [Fact]
    public void EquivalentSelections_ShareSameKey()
    {
        var a = TrackSelection.FromIndices(new[] { 0, 1 });
        var b = TrackSelection.FromIndices(new[] { 1, 0 });

        a.Should().Be(b);
        a.Key.Should().Be(b.Key);
        a.GetHashCode().Should().Be(b.GetHashCode());
    }

    [Fact]
    public void TryParse_IndexToken_SelectsExactlyThatTrack()
    {
        var ok = TrackSelection.TryParse("1", Tracks(), out var selection, out var error);

        ok.Should().BeTrue(error);
        selection.Indices.Should().Equal(1);
    }

    [Fact]
    public void TryParse_MixedTokens_UnionsThem()
    {
        var ok = TrackSelection.TryParse("0,audio", Tracks(), out var selection, out var error);

        ok.Should().BeTrue(error);
        selection.Indices.Should().Equal(0, 1, 2);
    }

    [Fact]
    public void TryParse_TypeToken_ExpandsToAllTracksOfType()
    {
        var ok = TrackSelection.TryParse("audio", Tracks(), out var selection, out var error);

        ok.Should().BeTrue(error);
        selection.Indices.Should().Equal(new[] { 1, 2 }, "both audio tracks, not just the first");
    }

    [Fact]
    public void TryParse_All_SelectsEverything()
    {
        var ok = TrackSelection.TryParse("all", Tracks(), out var selection, out var error);

        ok.Should().BeTrue(error);
        selection.Indices.Should().Equal(0, 1, 2);
    }

    [Fact]
    public void TryParse_UnknownToken_Fails()
    {
        TrackSelection.TryParse("nope", Tracks(), out _, out var error).Should().BeFalse();
        error.Should().Contain("nope");
    }

    [Fact]
    public void TryParse_MissingIndex_Fails()
    {
        TrackSelection.TryParse("9", Tracks(), out _, out var error).Should().BeFalse();
        error.Should().Contain("9");
    }

    [Fact]
    public void TryParse_TypeWithoutTracks_Fails()
    {
        TrackSelection.TryParse("subtitle", Tracks(), out _, out var error).Should().BeFalse();
        error.Should().Contain("subtitle");
    }

    [Fact]
    public void TryParse_Empty_Fails()
    {
        TrackSelection.TryParse(" ", Tracks(), out _, out _).Should().BeFalse();
    }
}
