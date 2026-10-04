using System;
using Avalonia;
using Avalonia.Controls;

namespace NtStreamer.Client.Ui.Controls;

/// <summary>
/// Arranges children in equal-width columns and wraps them to the next row. When the available width drops
/// below <see cref="Breakpoint"/> the grid collapses to a single column, so cards and charts stack on phones.
/// Children are laid out in source order and, unlike a <see cref="Grid"/>, need no row/column attributes.
/// </summary>
public sealed class ResponsiveGrid : Panel
{
    public static readonly StyledProperty<int> ColumnsProperty =
        AvaloniaProperty.Register<ResponsiveGrid, int>(nameof(Columns), 2);

    public static readonly StyledProperty<double> BreakpointProperty =
        AvaloniaProperty.Register<ResponsiveGrid, double>(nameof(Breakpoint), 600);

    public static readonly StyledProperty<double> ColumnSpacingProperty =
        AvaloniaProperty.Register<ResponsiveGrid, double>(nameof(ColumnSpacing), 12);

    public static readonly StyledProperty<double> RowSpacingProperty =
        AvaloniaProperty.Register<ResponsiveGrid, double>(nameof(RowSpacing), 12);

    static ResponsiveGrid()
    {
        AffectsMeasure<ResponsiveGrid>(
            ColumnsProperty, BreakpointProperty, ColumnSpacingProperty, RowSpacingProperty);
    }

    /// <summary>Number of columns shown while the width is at least <see cref="Breakpoint"/>.</summary>
    public int Columns
    {
        get => GetValue(ColumnsProperty);
        set => SetValue(ColumnsProperty, value);
    }

    /// <summary>Width below which everything is shown in a single column.</summary>
    public double Breakpoint
    {
        get => GetValue(BreakpointProperty);
        set => SetValue(BreakpointProperty, value);
    }

    public double ColumnSpacing
    {
        get => GetValue(ColumnSpacingProperty);
        set => SetValue(ColumnSpacingProperty, value);
    }

    public double RowSpacing
    {
        get => GetValue(RowSpacingProperty);
        set => SetValue(RowSpacingProperty, value);
    }

    private int EffectiveColumns(double width) => width < Breakpoint ? 1 : Math.Max(1, Columns);

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Children.Count == 0)
            return default;

        var columns = EffectiveColumns(availableSize.Width);
        var columnWidth = double.IsFinite(availableSize.Width)
            ? Math.Max(0, (availableSize.Width - ColumnSpacing * (columns - 1)) / columns)
            : double.PositiveInfinity;

        var rowHeights = new double[(Children.Count + columns - 1) / columns];

        for (var i = 0; i < Children.Count; i++)
        {
            var child = Children[i];
            child.Measure(new Size(columnWidth, double.PositiveInfinity));

            var row = i / columns;
            if (child.DesiredSize.Height > rowHeights[row])
                rowHeights[row] = child.DesiredSize.Height;
        }

        var height = 0.0;
        for (var r = 0; r < rowHeights.Length; r++)
        {
            height += rowHeights[r];
            if (r < rowHeights.Length - 1)
                height += RowSpacing;
        }

        var width = double.IsFinite(availableSize.Width)
            ? availableSize.Width
            : columnWidth * columns + ColumnSpacing * (columns - 1);

        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Children.Count == 0)
            return finalSize;

        var columns = EffectiveColumns(finalSize.Width);
        var columnWidth = Math.Max(0, (finalSize.Width - ColumnSpacing * (columns - 1)) / columns);
        var rows = (Children.Count + columns - 1) / columns;

        var rowHeights = new double[rows];
        for (var i = 0; i < Children.Count; i++)
        {
            var row = i / columns;
            if (Children[i].DesiredSize.Height > rowHeights[row])
                rowHeights[row] = Children[i].DesiredSize.Height;
        }

        var y = 0.0;
        for (var r = 0; r < rows; r++)
        {
            for (var c = 0; c < columns; c++)
            {
                var index = r * columns + c;
                if (index >= Children.Count)
                    break;

                Children[index].Arrange(new Rect(c * (columnWidth + ColumnSpacing), y, columnWidth, rowHeights[r]));
            }

            y += rowHeights[r] + RowSpacing;
        }

        return finalSize;
    }
}
