using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;

namespace SaveVault.Desktop.Tests;

/// <summary>The embedded fonts load from the app itself, not from whatever the machine has installed.</summary>
public sealed class FontTests
{
    [AvaloniaTheory]
    [InlineData("SvMono", "JetBrains Mono", FontWeight.Normal)]
    [InlineData("SvMono", "JetBrains Mono", FontWeight.Medium)]
    [InlineData("SvDisplay", "Space Grotesk", FontWeight.Bold)]
    public void The_design_fonts_are_embedded(string token, string family, FontWeight weight)
    {
        var font = Assert.IsType<FontFamily>(Avalonia.Application.Current!.FindResource(token));

        Assert.True(FontManager.Current.TryGetGlyphTypeface(new Typeface(font, FontStyle.Normal, weight), out var glyphs));
        Assert.StartsWith(family, glyphs.FamilyName, StringComparison.Ordinal); // static files may add the weight
        Assert.Equal(weight, glyphs.Weight);
    }
}
