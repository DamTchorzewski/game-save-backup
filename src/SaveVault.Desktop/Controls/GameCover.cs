using System.Globalization;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace SaveVault.Desktop.Controls;

/// <summary>
/// The placeholder art of a game: a dark gradient whose hue comes from the title, a faint vault grid and the initials.
/// The same title always gets the same cover. SaveVault ships no game art (DESIGN.md); real covers from the user's
/// launchers can replace this later.
/// </summary>
public sealed class GameCover : Control
{
    public static readonly StyledProperty<string?> TitleProperty =
        AvaloniaProperty.Register<GameCover, string?>(nameof(Title));

    public static readonly StyledProperty<double> CornerRadiusProperty =
        AvaloniaProperty.Register<GameCover, double>(nameof(CornerRadius), 8);

    /// <summary>Hero mode: the initials sit large on the right and fade out, leaving room for text on the left.</summary>
    public static readonly StyledProperty<bool> IsHeroProperty =
        AvaloniaProperty.Register<GameCover, bool>(nameof(IsHero));

    /// <summary>The game's own art; when set it is drawn instead of the generated cover (filling, centred).</summary>
    public static readonly StyledProperty<IImage?> ImageProperty =
        AvaloniaProperty.Register<GameCover, IImage?>(nameof(Image));

    static GameCover() =>
        AffectsRender<GameCover>(TitleProperty, CornerRadiusProperty, IsHeroProperty, ImageProperty);

    public IImage? Image
    {
        get => GetValue(ImageProperty);
        set => SetValue(ImageProperty, value);
    }

    public string? Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public double CornerRadius
    {
        get => GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    public bool IsHero
    {
        get => GetValue(IsHeroProperty);
        set => SetValue(IsHeroProperty, value);
    }

    /// <summary>A stable hue for a title (FNV-1a), 0 to 360.</summary>
    public static double HueOf(string? title)
    {
        var hash = 2166136261u;
        foreach (var c in title ?? "")
        {
            hash = (hash ^ c) * 16777619u;
        }

        return hash % 360;
    }

    public static string InitialsOf(string? title)
    {
        var words = (title ?? "").Split([' ', ':', '-', '_'], StringSplitOptions.RemoveEmptyEntries)
            .Where(w => char.IsLetterOrDigit(w[0]))
            .ToArray();
        return words.Length switch
        {
            0 => "?",
            1 => words[0][..Math.Min(2, words[0].Length)].ToUpperInvariant(),
            _ => string.Concat(words[0][0], words[1][0]).ToUpperInvariant(),
        };
    }

    public override void Render(DrawingContext context)
    {
        var bounds = new Rect(Bounds.Size);
        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            return;
        }

        if (Image is { Size: { Width: > 0, Height: > 0 } imageSize } image)
        {
            // Uniform to fill: the image covers the whole control, cut at the longer side.
            var scale = Math.Max(bounds.Width / imageSize.Width, bounds.Height / imageSize.Height);
            var source = new Rect(
                (imageSize.Width - (bounds.Width / scale)) / 2,
                IsHero ? 0 : (imageSize.Height - (bounds.Height / scale)) / 2,
                bounds.Width / scale,
                bounds.Height / scale);
            using (context.PushClip(new RoundedRect(bounds, CornerRadius)))
            {
                context.DrawImage(image, source, bounds);
            }

            return;
        }

        var hue = HueOf(Title);
        var deep = HsvColor.FromHsv(hue, 0.70, 0.22).ToRgb();
        var mid = HsvColor.FromHsv((hue + 40) % 360, 0.60, 0.42).ToRgb();
        var glow = HsvColor.FromHsv((hue + 80) % 360, 0.55, 0.78).ToRgb();
        var background = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
            GradientStops = { new GradientStop(deep, 0), new GradientStop(mid, 0.65), new GradientStop(glow, 1.4) },
        };

        using (context.PushClip(new RoundedRect(bounds, CornerRadius)))
        {
            context.DrawRectangle(background, null, bounds);

            // A faint isometric grid: the "vault" texture.
            var grid = new Pen(new SolidColorBrush(Colors.White, 0.06), 1);
            var step = Math.Max(10, bounds.Height / 6);
            for (var x = -bounds.Height; x < bounds.Width; x += step)
            {
                context.DrawLine(grid, new Point(x, bounds.Height), new Point(x + bounds.Height, 0));
            }

            var size = IsHero ? bounds.Height * 0.95 : bounds.Height * 0.42;
            var text = new FormattedText(InitialsOf(Title), CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.Black), size,
                new SolidColorBrush(Colors.White, IsHero ? 0.10 : 0.92));
            var origin = IsHero
                ? new Point(bounds.Width - text.Width - (bounds.Height * 0.1), (bounds.Height - text.Height) / 2)
                : new Point((bounds.Width - text.Width) / 2, (bounds.Height - text.Height) / 2);
            context.DrawText(text, origin);
        }
    }
}
