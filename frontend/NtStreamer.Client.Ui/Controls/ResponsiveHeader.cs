using System;
using Avalonia;
using Avalonia.Controls;

namespace NtStreamer.Client.Ui.Controls;

/// <summary>
/// A responsive row of children: while wide, the first child fills the remaining width and the
/// following children keep their content width on the right; once the width drops below
/// <see cref="Breakpoint"/> the children stack vertically. Replaces the
/// <c>Grid ColumnDefinitions="*,Auto..."</c> rows that overlapped on phones.
/// </summary>
/// <remarks>
/// Used both for one-line headers (title + actions) and for two-column bodies, where the stretching
/// child is the list and the fixed one is the detail card beside it. A child with an explicit
/// <c>Width</c> keeps that width while there is room for it and yields to a tighter constraint
/// otherwise, so the fixed column never pushes the row out of a narrow window.
/// </remarks>
public sealed class ResponsiveHeader : Panel
{
    public static readonly StyledProperty<double> BreakpointProperty =
        AvaloniaProperty.Register<ResponsiveHeader, double>(nameof(Breakpoint), 600);

    public static readonly StyledProperty<double> SpacingProperty =
        AvaloniaProperty.Register<ResponsiveHeader, double>(nameof(Spacing), 8);

    static ResponsiveHeader()
    {
        AffectsMeasure<ResponsiveHeader>(BreakpointProperty, SpacingProperty);
    }

    /// <summary>Width below which children stack vertically.</summary>
    public double Breakpoint
    {
        get => GetValue(BreakpointProperty);
        set => SetValue(BreakpointProperty, value);
    }

    public double Spacing
    {
        get => GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    private bool IsStacked(double width) => width < Breakpoint;

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Children.Count == 0)
            return default;

        if (IsStacked(availableSize.Width))
        {
            var width = 0.0;
            var height = 0.0;

            for (var i = 0; i < Children.Count; i++)
            {
                var child = Children[i];
                child.Measure(new Size(availableSize.Width, double.PositiveInfinity));
                width = Math.Max(width, child.DesiredSize.Width);

                if (i > 0)
                    height += Spacing;
                height += child.DesiredSize.Height;
            }

            return new Size(double.IsFinite(availableSize.Width) ? availableSize.Width : width, height);
        }

        var autoWidth = 0.0;
        var autoHeight = 0.0;

        for (var i = 1; i < Children.Count; i++)
        {
            var child = Children[i];
            child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            autoWidth += child.DesiredSize.Width;
            autoHeight = Math.Max(autoHeight, child.DesiredSize.Height);
        }

        var spacing = Spacing * Math.Max(0, Children.Count - 1);
        var firstWidth = double.IsFinite(availableSize.Width)
            ? Math.Max(0, availableSize.Width - autoWidth - spacing)
            : double.PositiveInfinity;

        var first = Children[0];
        first.Measure(new Size(firstWidth, double.PositiveInfinity));

        var width2 = double.IsFinite(availableSize.Width)
            ? availableSize.Width
            : first.DesiredSize.Width + autoWidth + spacing;

        return new Size(width2, Math.Max(first.DesiredSize.Height, autoHeight));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Children.Count == 0)
            return finalSize;

        if (IsStacked(finalSize.Width))
        {
            var y = 0.0;
            foreach (var child in Children)
            {
                child.Arrange(new Rect(0, y, finalSize.Width, child.DesiredSize.Height));
                y += child.DesiredSize.Height + Spacing;
            }

            return finalSize;
        }

        var autoWidth = 0.0;
        for (var i = 1; i < Children.Count; i++)
            autoWidth += Children[i].DesiredSize.Width;

        var spacing = Spacing * Math.Max(0, Children.Count - 1);
        var firstWidth = Math.Max(0, finalSize.Width - autoWidth - spacing);

        Children[0].Arrange(new Rect(0, 0, firstWidth, finalSize.Height));

        var x = firstWidth + Spacing;
        for (var i = 1; i < Children.Count; i++)
        {
            var child = Children[i];
            child.Arrange(new Rect(x, 0, child.DesiredSize.Width, finalSize.Height));
            x += child.DesiredSize.Width + Spacing;
        }

        return finalSize;
    }
}
