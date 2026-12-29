using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;

namespace SLSKDONET.Views.Avalonia.Controls;

/// <summary>
/// The tool panels of Cue Forge. With <see cref="Columns"/> 0 they lie on top of each other and tabs decide which one
/// is visible; otherwise all of them show side by side, and when there are more panels than columns the last columns
/// hold two, one above the other.
/// </summary>
public sealed class ToolBoard : Panel
{
    public static readonly StyledProperty<int> ColumnsProperty = AvaloniaProperty.Register<ToolBoard, int>(nameof(Columns));
    public int Columns { get => GetValue(ColumnsProperty); set => SetValue(ColumnsProperty, value); }

    static ToolBoard() => AffectsMeasure<ToolBoard>(ColumnsProperty);

    private readonly List<(Control Panel, Rect Place)> _places = new();

    protected override Size MeasureOverride(Size availableSize)
    {
        _places.Clear();
        var shown = Children.Where(c => c.IsVisible).ToList();
        if (Columns <= 0 || shown.Count == 0 || double.IsInfinity(availableSize.Width) || double.IsInfinity(availableSize.Height))
            return base.MeasureOverride(availableSize);

        int columns = Math.Clamp(Columns, (shown.Count + 1) / 2, shown.Count), doubled = shown.Count - columns, next = 0;
        double width = availableSize.Width / columns, height = availableSize.Height;
        for (int column = 0; column < columns; column++)
        {
            double x = column * width;
            var top = shown[next++];
            if (column < columns - doubled) { Put(top, new Rect(x, 0, width, height)); continue; }
            var bottom = shown[next++];
            double split = Split(Wanted(top, width, height), Wanted(bottom, width, height), height);
            Put(top, new Rect(x, 0, width, split));
            Put(bottom, new Rect(x, split, width, height - split));
        }
        return availableSize;
    }

    private static double Wanted(Control panel, double width, double height)
    {
        panel.Measure(new Size(width, height));
        return panel.DesiredSize.Height;
    }

    /// <summary>Where the lower panel starts: each gets what it needs, and when that doesn't fit neither takes more than
    /// half unless the other can spare it.</summary>
    public static double Split(double top, double bottom, double height) =>
        top + bottom <= height ? top
        : bottom <= height / 2 ? height - bottom
        : top <= height / 2 ? top
        : height / 2;

    private void Put(Control panel, Rect place)
    {
        panel.Measure(place.Size);
        _places.Add((panel, place));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (_places.Count == 0) return base.ArrangeOverride(finalSize);
        foreach (var (panel, place) in _places) panel.Arrange(place);
        return finalSize;
    }
}
