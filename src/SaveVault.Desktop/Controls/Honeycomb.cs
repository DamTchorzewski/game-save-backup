using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace SaveVault.Desktop.Controls;

/// <summary>
/// The Corruption Guard matrix: rows of hexagons as wide as the card, one lit cell per checked snapshot (flagged ones
/// in amber, first) and the cells not used yet dimmed. With more snapshots than cells every cell is lit.
/// </summary>
public sealed class Honeycomb : Control
{
    public static readonly StyledProperty<int> CheckedProperty =
        AvaloniaProperty.Register<Honeycomb, int>(nameof(Checked));

    public static readonly StyledProperty<int> FlaggedProperty =
        AvaloniaProperty.Register<Honeycomb, int>(nameof(Flagged));

    public static readonly StyledProperty<int> RowsProperty =
        AvaloniaProperty.Register<Honeycomb, int>(nameof(Rows), 3);

    public static readonly StyledProperty<double> CellProperty =
        AvaloniaProperty.Register<Honeycomb, double>(nameof(Cell), 16);

    static Honeycomb()
    {
        AffectsRender<Honeycomb>(CheckedProperty, FlaggedProperty, RowsProperty, CellProperty);
        AffectsMeasure<Honeycomb>(RowsProperty, CellProperty);
    }

    public Honeycomb() => ActualThemeVariantChanged += (_, _) => InvalidateVisual();

    /// <summary>Snapshots the guard checked.</summary>
    public int Checked
    {
        get => GetValue(CheckedProperty);
        set => SetValue(CheckedProperty, value);
    }

    /// <summary>Of those, the ones it flagged.</summary>
    public int Flagged
    {
        get => GetValue(FlaggedProperty);
        set => SetValue(FlaggedProperty, value);
    }

    public int Rows
    {
        get => GetValue(RowsProperty);
        set => SetValue(RowsProperty, value);
    }

    /// <summary>The width of one cell; the height is a little more.</summary>
    public double Cell
    {
        get => GetValue(CellProperty);
        set => SetValue(CellProperty, value);
    }

    private double Step => Cell + 1.5;

    private double RowStep => Cell * 0.86;

    /// <summary>How many cells fit across this width.</summary>
    public int ColumnsFor(double width) => Math.Max(1, (int)((width - Step / 2) / Step));

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? Step * 12 : availableSize.Width;
        return new Size(width, Cell * 1.15 + (Rows - 1) * RowStep);
    }

    public override void Render(DrawingContext context)
    {
        var columns = ColumnsFor(Bounds.Width);
        var good = Brush("SvSuccessBrush");
        var rim = Brush("SvPrimaryBrush");
        var warning = Brush("SvWarningBrush");
        var dim = new Pen(Brush("SvBorderBrush"), 1.2);
        var flagged = Math.Min(Flagged, Checked);
        var r = Cell / 2;
        for (var row = 0; row < Rows; row++)
        {
            for (var column = 0; column < columns; column++)
            {
                var index = row * columns + column;
                var cx = r + column * Step + (row % 2 == 1 ? Step / 2 : 0);
                if (cx + r > Bounds.Width)
                {
                    continue;
                }

                var cy = Cell * 0.575 + row * RowStep;
                var hex = Hexagon(cx, cy, r * 0.94);
                if (index >= Checked)
                {
                    context.DrawGeometry(null, dim, hex);
                }
                else
                {
                    var isFlagged = index < flagged;
                    context.DrawGeometry(isFlagged ? warning : good, new Pen(isFlagged ? warning : rim, 1.2), hex);
                    context.DrawGeometry(Brush("SvSurfaceBrush"), null, Hexagon(cx, cy, r * 0.36));
                }
            }
        }
    }

    private static StreamGeometry Hexagon(double cx, double cy, double r)
    {
        var geometry = new StreamGeometry();
        using var g = geometry.Open();
        var h = r * 1.15;
        g.BeginFigure(new Point(cx, cy - h), true);
        g.LineTo(new Point(cx + r, cy - h / 2));
        g.LineTo(new Point(cx + r, cy + h / 2));
        g.LineTo(new Point(cx, cy + h));
        g.LineTo(new Point(cx - r, cy + h / 2));
        g.LineTo(new Point(cx - r, cy - h / 2));
        g.EndFigure(true);
        return geometry;
    }

    private IBrush Brush(string key) =>
        this.TryFindResource(key, ActualThemeVariant, out var value) && value is IBrush brush ? brush : Brushes.Gray;
}
