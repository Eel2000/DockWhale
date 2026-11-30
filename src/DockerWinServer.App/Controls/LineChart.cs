using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace DockerWinServer.App.Controls;

/// <summary>A small area chart for one series: values from 0 up to <see cref="Max"/>, oldest on the left.</summary>
public sealed class LineChart : Control
{
    public static readonly StyledProperty<IReadOnlyList<double>?> ValuesProperty =
        AvaloniaProperty.Register<LineChart, IReadOnlyList<double>?>(nameof(Values));

    public static readonly StyledProperty<double> MaxProperty =
        AvaloniaProperty.Register<LineChart, double>(nameof(Max), 100);

    public static readonly StyledProperty<IBrush?> StrokeProperty =
        AvaloniaProperty.Register<LineChart, IBrush?>(nameof(Stroke));

    public static readonly StyledProperty<IBrush?> GridBrushProperty =
        AvaloniaProperty.Register<LineChart, IBrush?>(nameof(GridBrush));

    static LineChart() => AffectsRender<LineChart>(ValuesProperty, MaxProperty, StrokeProperty, GridBrushProperty);

    public IReadOnlyList<double>? Values { get => GetValue(ValuesProperty); set => SetValue(ValuesProperty, value); }
    public double Max { get => GetValue(MaxProperty); set => SetValue(MaxProperty, value); }
    public IBrush? Stroke { get => GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
    public IBrush? GridBrush { get => GetValue(GridBrushProperty); set => SetValue(GridBrushProperty, value); }

    public override void Render(DrawingContext context)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w <= 2 || h <= 2) return;

        if (GridBrush is { } grid)
        {
            var pen = new Pen(grid, 1);
            for (var i = 0; i <= 3; i++)
            {
                var y = Math.Round(h * i / 3.0) + 0.5;
                context.DrawLine(pen, new Point(0, Math.Min(y, h - 0.5)), new Point(w, Math.Min(y, h - 0.5)));
            }
        }

        if (Values is not { Count: > 0 } values || Stroke is not { } stroke) return;

        var max = Max <= 0 ? 1 : Max;
        var step = values.Count > 1 ? w / (values.Count - 1) : 0;
        Point At(int i) => new(values.Count > 1 ? i * step : w, h - Math.Clamp(values[i] / max, 0, 1) * (h - 3) - 1.5);

        var area = new StreamGeometry();
        using (var g = area.Open())
        {
            g.BeginFigure(new Point(At(0).X, h), true);
            for (var i = 0; i < values.Count; i++) g.LineTo(At(i));
            g.LineTo(new Point(At(values.Count - 1).X, h));
            g.EndFigure(true);
        }

        var fill = stroke is ISolidColorBrush solid ? new SolidColorBrush(solid.Color, 0.14) : null;
        if (fill is not null) context.DrawGeometry(fill, null, area);

        var line = new StreamGeometry();
        using (var g = line.Open())
        {
            g.BeginFigure(At(0), false);
            for (var i = 1; i < values.Count; i++) g.LineTo(At(i));
            g.EndFigure(false);
        }
        context.DrawGeometry(null, new Pen(stroke, 1.8, lineJoin: PenLineJoin.Round), line);
    }
}
