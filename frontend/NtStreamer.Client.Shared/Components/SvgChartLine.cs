using NtStreamer.Client.Shared.ViewModels;

namespace NtStreamer.Client.Shared.Components;

/// <summary>Одна линия для <see cref="SvgLineChart"/>. Color - любой CSS-цвет, в том числе var(...).</summary>
public sealed record SvgChartLine(MetricHistory History, string Color, bool Fill = false);
