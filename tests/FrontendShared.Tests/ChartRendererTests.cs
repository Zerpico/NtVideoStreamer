using Avalonia;
using FluentAssertions;
using LiveChartsCore.SkiaSharpView.Avalonia;
using NtStreamer.Client.Core.Models.Metrics;
using NtStreamer.Client.Ui.Controls;

namespace FrontendShared.Tests;

public sealed class ChartRendererTests
{
    [Fact]
    public void Render_KeepsSeriesOnSecondTick()
    {
        var chart = new CartesianChart();
        long t0 = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        ChartRenderer.Render(chart, Points(t0, 5, "bitrate"), _ => "#FF0000");
        chart.Series.Should().ContainSingle();

        // Раньше имя серии терялось на втором тике: RemoveMissingSeries удалял её,
        // и графики исчезали, хотя значения в текстовых полях продолжали обновляться.
        ChartRenderer.Render(chart, Points(t0 + 1000, 5, "bitrate"), _ => "#FF0000");
        chart.Series.Should().ContainSingle();
    }

    [Fact]
    public void Render_RemovesSeriesThatDisappeared()
    {
        var chart = new CartesianChart();
        long t0 = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        ChartRenderer.Render(chart, [.. Points(t0, 3, "a"), .. Points(t0, 3, "b")], _ => "#FF0000");
        chart.Series.Should().HaveCount(2);

        ChartRenderer.Render(chart, Points(t0 + 1000, 3, "a"), _ => "#FF0000");
        chart.Series.Should().ContainSingle();
    }

    [Fact]
    public void Render_Compact_UsesSmallerLabelsAndWiderTimeStep()
    {
        var chart = new CartesianChart();
        chart.Measure(new Size(360, 200));
        chart.Arrange(new Rect(0, 0, 360, 200));
        long t0 = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        ChartRenderer.Render(chart, Points(t0, 10, "x"), _ => "#FF0000");

        chart.XAxes.First().TextSize.Should().Be(9.5);
        chart.YAxes.First().TextSize.Should().Be(9.5);
        chart.XAxes.First().MinStep.Should().Be(TimeSpan.FromSeconds(15).Ticks);
    }

    private static List<ChartPoint> Points(long start, int count, string series) =>
        Enumerable.Range(0, count)
            .Select(i => new ChartPoint { Ts = start + i * 1000, Value = i, Series = series })
            .ToList();
}
