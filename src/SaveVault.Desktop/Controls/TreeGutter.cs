using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

using SaveVault.Desktop.ViewModels;

namespace SaveVault.Desktop.Controls;

/// <summary>
/// The graph column of one timeline entry: the lines of the tree that pass it, its node, and for a fork's heading the
/// curve from the line it left. Entries sit edge to edge, so the lines of one meet the next one's and the whole history
/// reads as one tree (ADR 0006: drawn, no chart package).
/// </summary>
public sealed class TreeGutter : Control
{
    /// <summary>How far a fork is indented from the line it left.</summary>
    public const double Indent = 30;

    /// <summary>Space left of the main line.</summary>
    public const double Pad = 20;

    public static readonly StyledProperty<TreeEntry?> EntryProperty =
        AvaloniaProperty.Register<TreeGutter, TreeEntry?>(nameof(Entry));

    public static readonly StyledProperty<bool> IsLatestProperty =
        AvaloniaProperty.Register<TreeGutter, bool>(nameof(IsLatest));

    public static readonly StyledProperty<bool> IsSafetyProperty =
        AvaloniaProperty.Register<TreeGutter, bool>(nameof(IsSafety));

    public static readonly StyledProperty<bool> IsSuspiciousProperty =
        AvaloniaProperty.Register<TreeGutter, bool>(nameof(IsSuspicious));

    private static readonly string[] LineBrushes = ["SvPrimaryBrush", "SvInfoBrush", "SvSuccessBrush", "SvTextMutedBrush"];

    static TreeGutter()
    {
        AffectsRender<TreeGutter>(EntryProperty, IsLatestProperty, IsSafetyProperty, IsSuspiciousProperty);
        AffectsMeasure<TreeGutter>(EntryProperty);
    }

    public TreeGutter() => ActualThemeVariantChanged += (_, _) => InvalidateVisual();

    public TreeEntry? Entry
    {
        get => GetValue(EntryProperty);
        set => SetValue(EntryProperty, value);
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

    /// <summary>The width an entry at this depth needs.</summary>
    public static double WidthFor(TreeEntry? entry) => entry switch
    {
        null or { Node: TreeNode.Main } => Pad * 2,
        { Node: TreeNode.Fork } => X(entry.Depth) + 18,
        _ => X(entry.Depth) + 12,
    };

    protected override Size MeasureOverride(Size availableSize) => new(WidthFor(Entry), 0);

    private static double X(int depth) => Pad + depth * Indent;

    public override void Render(DrawingContext context)
    {
        var entry = Entry;
        if (entry is null)
        {
            return;
        }

        var height = Bounds.Height;
        var cy = height / 2;
        foreach (var line in entry.Lines)
        {
            var lx = X(line.Depth);
            context.DrawLine(Pen(line.Colour), new Point(lx, line.Up ? 0 : cy), new Point(lx, line.Down ? height : cy));
        }

        var x = X(entry.Depth);
        var colour = Brush(LineBrushes[entry.Colour % LineBrushes.Length]);
        var surface = Brush("SvSurfaceBrush");
        switch (entry.Node)
        {
            case TreeNode.Fork:
                {
                    // The curve from the line this fork left, then a ringed node with the branch mark.
                    var px = X(entry.Depth - 1);
                    var geometry = new StreamGeometry();
                    using (var g = geometry.Open())
                    {
                        g.BeginFigure(new Point(px, cy - 18), false);
                        g.CubicBezierTo(new Point(px, cy - 4), new Point(px + 6, cy), new Point(x - 11, cy));
                        g.EndFigure(false);
                    }

                    context.DrawGeometry(null, Pen(entry.ParentColour), geometry);
                    context.DrawEllipse(surface, new Pen(Brush("SvTextMutedBrush"), 1.5), new Point(x, cy), 11, 11);
                    if (this.TryFindResource("IconBranch", ActualThemeVariant, out var icon) && icon is Geometry mark)
                    {
                        using (context.PushTransform(Matrix.CreateScale(0.5, 0.5) * Matrix.CreateTranslation(x - 6, cy - 6)))
                        {
                            context.DrawGeometry(null, new Pen(colour, 3.6) { LineCap = PenLineCap.Round }, mark);
                        }
                    }

                    break;
                }

            case TreeNode.Child:
                context.DrawLine(Pen(entry.Colour), new Point(x, cy), new Point(x + 12, cy));
                break;

            default:
                if (IsLatest && !IsSuspicious)
                {
                    context.DrawEllipse(Brush("SvPrimaryGlowBrush"), null, new Point(x, cy), 14, 14);
                    context.DrawEllipse(surface, new Pen(colour, 2), new Point(x, cy), 8, 8);
                    context.DrawEllipse(colour, null, new Point(x, cy), 4.5, 4.5);
                    break;
                }

                var (fill, stroke) = IsSuspicious ? (Brush("SvDangerBrush"), Brush("SvDangerBrush"))
                    : IsSafety ? (surface, Brush("SvWarningBrush"))
                    : (surface, colour);
                context.DrawEllipse(fill, new Pen(stroke, 2), new Point(x, cy), 6, 6);
                break;
        }
    }

    private Pen Pen(int colour) => new(Brush(LineBrushes[colour % LineBrushes.Length]), 2) { LineCap = PenLineCap.Round };

    private IBrush Brush(string key) =>
        this.TryFindResource(key, ActualThemeVariant, out var value) && value is IBrush brush ? brush : Brushes.Gray;
}
