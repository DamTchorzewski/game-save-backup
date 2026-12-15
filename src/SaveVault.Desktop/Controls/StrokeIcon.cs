using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace SaveVault.Desktop.Controls;

/// <summary>
/// A line icon on a 24 × 24 grid, drawn with a 2 px round stroke in the current text colour (the style of DESIGN.md).
/// The shapes are in Themes/Icons.axaml; they are SaveVault's own, so no icon package is needed (ADR 0006).
/// </summary>
public sealed class StrokeIcon : Control
{
    public static readonly StyledProperty<Geometry?> DataProperty =
        AvaloniaProperty.Register<StrokeIcon, Geometry?>(nameof(Data));

    public static readonly StyledProperty<IBrush?> ForegroundProperty =
        TextElement.ForegroundProperty.AddOwner<StrokeIcon>();

    public static readonly StyledProperty<double> StrokeWidthProperty =
        AvaloniaProperty.Register<StrokeIcon, double>(nameof(StrokeWidth), 2);

    static StrokeIcon()
    {
        AffectsRender<StrokeIcon>(DataProperty, ForegroundProperty, StrokeWidthProperty);
        FocusableProperty.OverrideDefaultValue<StrokeIcon>(false);
    }

    public StrokeIcon()
    {
        Width = 20;
        Height = 20;
    }

    public Geometry? Data
    {
        get => GetValue(DataProperty);
        set => SetValue(DataProperty, value);
    }

    public IBrush? Foreground
    {
        get => GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    public double StrokeWidth
    {
        get => GetValue(StrokeWidthProperty);
        set => SetValue(StrokeWidthProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        if (Data is null || Foreground is null || Bounds.Width <= 0)
        {
            return;
        }

        var scale = Math.Min(Bounds.Width, Bounds.Height) / 24;
        var pen = new Pen(Foreground, StrokeWidth / scale, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
        using (context.PushTransform(Matrix.CreateScale(scale, scale)
                                     * Matrix.CreateTranslation((Bounds.Width - (24 * scale)) / 2,
                                         (Bounds.Height - (24 * scale)) / 2)))
        {
            context.DrawGeometry(null, pen, Data);
        }
    }
}
