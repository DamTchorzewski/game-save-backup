using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

using SaveVault.Desktop.ViewModels;

namespace SaveVault.Desktop.Controls;

/// <summary>
/// The graph column of one timeline row: the node in its profile's lane, the lane's line up and down, the lanes of other
/// profiles passing by, and a curve for every profile that forked from this snapshot. Rows sit edge to edge, so the
/// lines of one row meet the next row's and the whole history reads as one tree (ADR 0006: drawn, no chart package).
/// </summary>
public sealed class TreeGutter : Control
{
    /// <summary>Distance between two lanes.</summary>
    public const double LaneWidth = 18;

    /// <summary>Space left of the first lane and right of the last.</summary>
    public const double Pad = 22;

    public static readonly StyledProperty<TreeRow?> RowProperty =
        AvaloniaProperty.Register<TreeGutter, TreeRow?>(nameof(Row));

    public static readonly StyledProperty<bool> IsLatestProperty =
        AvaloniaProperty.Register<TreeGutter, bool>(nameof(IsLatest));

    public static readonly StyledProperty<bool> IsSafetyProperty =
        AvaloniaProperty.Register<TreeGutter, bool>(nameof(IsSafety));

    public static readonly StyledProperty<bool> IsSuspiciousProperty =
        AvaloniaProperty.Register<TreeGutter, bool>(nameof(IsSuspicious));

    private static readonly string[] LaneBrushes = ["SvPrimaryBrush", "SvInfoBrush", "SvSuccessBrush", "SvTextMutedBrush"];

    static TreeGutter()
    {
        AffectsRender<TreeGutter>(RowProperty, IsLatestProperty, IsSafetyProperty, IsSuspiciousProperty);
        AffectsMeasure<TreeGutter>(RowProperty);
    }

    public TreeGutter() => ActualThemeVariantChanged += (_, _) => InvalidateVisual();

    public TreeRow? Row
    {
        get => GetValue(RowProperty);
        set => SetValue(RowProperty, value);
    }

    public bool IsLatest
    {
        get => GetValue(IsLatestProperty);
        set => SetValue(IsLatestProperty, value);
    }

    public bool IsSafety
    {
        get => GetValue(IsSafetyProperty);
        set => SetValue(IsSafetyProperty, value);
    }

    public bool IsSuspicious
    {
        get => GetValue(IsSuspiciousProperty);
        set => SetValue(IsSuspiciousProperty, value);
    }

    /// <summary>The width a history with this many lanes needs.</summary>
    public static double WidthFor(int lanes) => (Pad * 2) + (Math.Max(1, lanes) - 1) * LaneWidth;

    protected override Size MeasureOverride(Size availableSize) => new(WidthFor(Row?.Lanes ?? 1), 0);

    private static double X(int lane) => Pad + lane * LaneWidth;

    public override void Render(DrawingContext context)
    {
        var row = Row ?? TreeRow.Straight(false, false);
        var height = Bounds.Height;
        var cy = height / 2;
        foreach (var line in row.Through)
        {
            context.DrawLine(Pen(line.Colour), new Point(X(line.Lane), 0), new Point(X(line.Lane), height));
        }

        var x = X(row.Lane);
        var own = Pen(row.Colour);
        if (row.Up)
        {
            context.DrawLine(own, new Point(x, 0), new Point(x, cy));
        }

        if (row.Down)
        {
            context.DrawLine(own, new Point(x, cy), new Point(x, height));
        }

        // A fork leaves this snapshot: a curve from the node up into the forked profile's lane.
        foreach (var fork in row.Forks)
        {
            var fx = X(fork.Lane);
            var geometry = new StreamGeometry();
            using (var g = geometry.Open())
            {
                g.BeginFigure(new Point(fx, 0), false);
                g.CubicBezierTo(new Point(fx, cy * 0.85), new Point(fx - (fx - x) * 0.15, cy), new Point(x, cy));
                g.EndFigure(false);
            }

            context.DrawGeometry(null, Pen(fork.Colour), geometry);
        }

        var colour = Brush(LaneBrushes[row.Colour % LaneBrushes.Length]);
        var surface = Brush("SvSurfaceBrush");
        if (IsLatest && !IsSuspicious)
        {
            context.DrawEllipse(Brush("SvPrimaryGlowBrush"), null, new Point(x, cy), 15, 15);
            context.DrawEllipse(surface, new Pen(colour, 2), new Point(x, cy), 9, 9);
            context.DrawEllipse(colour, null, new Point(x, cy), 5, 5);
            return;
        }

        var (fill, stroke) = IsSuspicious ? (Brush("SvDangerBrush"), Brush("SvDangerBrush"))
            : IsSafety ? (surface, Brush("SvWarningBrush"))
            : (surface, colour);
        context.DrawEllipse(fill, new Pen(stroke, 2), new Point(x, cy), 6, 6);
    }

    private Pen Pen(int colour) => new(Brush(LaneBrushes[colour % LaneBrushes.Length]), 2) { LineCap = PenLineCap.Round };

    private IBrush Brush(string key) =>
        this.TryFindResource(key, ActualThemeVariant, out var value) && value is IBrush brush ? brush : Brushes.Gray;
}
