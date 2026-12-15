using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace SaveVault.Desktop.Controls;

/// <summary>
/// A ring showing the share of space deduplication saves: the track is everything every version would take, the lit
/// arc is what was saved. Drawn directly, so no chart package is needed (ADR 0006).
/// </summary>
public sealed class DedupRing : Control
{
    public static readonly StyledProperty<double> ValueProperty =
        AvaloniaProperty.Register<DedupRing, double>(nameof(Value));

    public static readonly StyledProperty<IBrush?> TrackProperty =
        AvaloniaProperty.Register<DedupRing, IBrush?>(nameof(Track));

    public static readonly StyledProperty<IBrush?> FillProperty =
        AvaloniaProperty.Register<DedupRing, IBrush?>(nameof(Fill));

    public static readonly StyledProperty<double> ThicknessProperty =
        AvaloniaProperty.Register<DedupRing, double>(nameof(Thickness), 12);

    static DedupRing() => AffectsRender<DedupRing>(ValueProperty, TrackProperty, FillProperty, ThicknessProperty);

    /// <summary>0 to 1.</summary>
    public double Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public IBrush? Track
    {
        get => GetValue(TrackProperty);
        set => SetValue(TrackProperty, value);
    }

    public IBrush? Fill
    {
        get => GetValue(FillProperty);
        set => SetValue(FillProperty, value);
    }

    public double Thickness
    {
        get => GetValue(ThicknessProperty);
        set => SetValue(ThicknessProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        var size = Math.Min(Bounds.Width, Bounds.Height);
        if (size <= Thickness * 2)
        {
            return;
        }

        var center = new Point(Bounds.Width / 2, Bounds.Height / 2);
        var radius = (size - Thickness) / 2;
        if (Track is not null)
        {
            context.DrawEllipse(null, new Pen(Track, Thickness), center, radius, radius);
        }

        var value = Math.Clamp(Value, 0, 1);
        if (Fill is null || value <= 0)
        {
            return;
        }

        var pen = new Pen(Fill, Thickness, lineCap: PenLineCap.Round);
        if (value >= 0.999)
        {
            context.DrawEllipse(null, pen, center, radius, radius);
            return;
        }

        var end = (-90 + (value * 360)) * Math.PI / 180;
        var start = new Point(center.X, center.Y - radius);
        var stop = new Point(center.X + (radius * Math.Cos(end)), center.Y + (radius * Math.Sin(end)));
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            g.BeginFigure(start, false);
            g.ArcTo(stop, new Size(radius, radius), 0, value > 0.5, SweepDirection.Clockwise);
            g.EndFigure(false);
        }

        context.DrawGeometry(null, pen, geometry);
    }
}
