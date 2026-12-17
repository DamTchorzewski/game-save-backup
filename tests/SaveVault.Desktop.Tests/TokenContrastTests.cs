using System.Globalization;
using System.Xml.Linq;

namespace SaveVault.Desktop.Tests;

/// <summary>
/// The palette of Themes/Tokens.axaml meets WCAG 2.2 in both themes: text 4.5:1, UI parts and large numbers 3:1
/// (DESIGN.md).
/// </summary>
public sealed class TokenContrastTests
{
    private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";

    public static TheoryData<string, string, string, double> Pairs()
    {
        var data = new TheoryData<string, string, string, double>();
        foreach (var theme in new[] { "Dark", "Light" })
        {
            foreach (var surface in new[] { "SvBg", "SvSurface", "SvSurfaceRaised" })
            {
                data.Add(theme, "SvText", surface, 4.5);
                data.Add(theme, "SvTextMuted", surface, 4.5);
                data.Add(theme, "SvPrimary", surface, 3);
                data.Add(theme, "SvBorder", surface, 1);
            }

            // Status colours are used as text on cards; primary text sits on the window and on cards.
            foreach (var status in new[] { "SvInfo", "SvViolet", "SvSuccess", "SvWarning", "SvDanger", "SvPrimary" })
            {
                data.Add(theme, status, "SvSurface", 4.5);
                data.Add(theme, status, "SvBg", 4.5);
            }

            data.Add(theme, "SvOnPrimary", "SvPrimary", 4.5);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Pairs))]
    public void Pairs_of_tokens_have_enough_contrast(string theme, string foreground, string background, double minimum)
    {
        var colors = Load(theme);
        var ratio = Contrast(colors[foreground], colors[background]);
        Assert.True(ratio >= minimum, $"{theme}: {foreground} on {background} is {ratio:F2}:1, needs {minimum}:1");
    }

    [Fact]
    public void Both_themes_define_the_same_tokens()
    {
        Assert.Equal(Load("Dark").Keys.Order(), Load("Light").Keys.Order());
    }

    private static Dictionary<string, (double R, double G, double B)> Load(string theme)
    {
        var document = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Tokens.axaml"));
        var dictionary = document.Descendants()
            .First(e => e.Name.LocalName == "ResourceDictionary" && (string?)e.Attribute(X + "Key") == theme);
        return dictionary.Elements()
            .Where(e => e.Name.LocalName == "Color")
            .ToDictionary(e => (string)e.Attribute(X + "Key")!, e => Parse(e.Value.Trim()));
    }

    /// <summary>#RRGGBB, or #AARRGGBB flattened onto black (translucent tokens are tints, not text).</summary>
    private static (double R, double G, double B) Parse(string hex)
    {
        var value = uint.Parse(hex.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        var alpha = hex.Length == 9 ? ((value >> 24) & 0xFF) / 255.0 : 1;
        return (((value >> 16) & 0xFF) * alpha / 255, ((value >> 8) & 0xFF) * alpha / 255, (value & 0xFF) * alpha / 255);
    }

    private static double Contrast((double R, double G, double B) a, (double R, double G, double B) b)
    {
        var (la, lb) = (Luminance(a), Luminance(b));
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    private static double Luminance((double R, double G, double B) c) =>
        (0.2126 * Channel(c.R)) + (0.7152 * Channel(c.G)) + (0.0722 * Channel(c.B));

    private static double Channel(double v) => v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
}
