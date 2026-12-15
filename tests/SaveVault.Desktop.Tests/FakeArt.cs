using SaveVault.Application.Games;
using SaveVault.Application.Saves;
using SaveVault.Domain.Games;

using SkiaSharp;

namespace SaveVault.Desktop.Tests;

/// <summary>
/// Art for the fictional demo games, drawn here: a sky, a sun and hills in the title's colours, and the title as a
/// logo. Screenshots and the README never show a publisher's art (DESIGN.md).
/// </summary>
internal sealed class FakeArt(string folder) : IGameArt
{
    private readonly Dictionary<(string, ArtKind), string> _chosen = [];

    /// <summary>Games that have art; the others keep the generated cover, as a game without any art would.</summary>
    public HashSet<string> WithArt { get; } = new(StringComparer.Ordinal);

    public Task<GameArtwork> GetAsync(DetectedGame game, CancellationToken cancellationToken)
    {
        var key = GameKey.Of(game);
        if (!WithArt.Contains(game.Title))
        {
            return Task.FromResult(new GameArtwork(_chosen.GetValueOrDefault((key, ArtKind.Cover)), null, null, null));
        }

        var hue = Hue(game.Title);
        return Task.FromResult(new GameArtwork(
            _chosen.GetValueOrDefault((key, ArtKind.Cover)) ?? Draw(key, "cover", 400, 600, hue, game.Title, logo: false),
            _chosen.GetValueOrDefault((key, ArtKind.Hero)) ?? Draw(key, "hero", 1600, 520, hue, game.Title, logo: false),
            _chosen.GetValueOrDefault((key, ArtKind.Logo)) ?? Draw(key, "logo", 640, 180, hue, game.Title, logo: true),
            null));
    }

    public Task<IReadOnlyList<ArtChoice>> ChoicesAsync(DetectedGame game, ArtKind kind, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ArtChoice>>(
        [
            .. Enumerable.Range(1, 3).Select(i => new ArtChoice($"fake://{i}", $"fake://{i}", "SteamGridDB")),
        ]);

    public Task<byte[]?> PreviewAsync(string url, CancellationToken cancellationToken) =>
        Task.FromResult<byte[]?>(File.ReadAllBytes(Draw("preview", url[7..], 120, 180, 40 * int.Parse(url[7..],
            System.Globalization.CultureInfo.InvariantCulture), "", logo: false)));

    public Task SetAsync(DetectedGame game, ArtKind kind, string urlOrFile, CancellationToken cancellationToken)
    {
        var path = urlOrFile.StartsWith("fake://", StringComparison.Ordinal)
            ? Draw(GameKey.Of(game), $"chosen-{urlOrFile[7..]}", 400, 600, 200, game.Title, logo: false)
            : urlOrFile;
        _chosen[(GameKey.Of(game), kind)] = path;
        return Task.CompletedTask;
    }

    public Task ResetAsync(DetectedGame game, ArtKind kind, CancellationToken cancellationToken)
    {
        _chosen.Remove((GameKey.Of(game), kind));
        return Task.CompletedTask;
    }

    private static float Hue(string title) =>
        title.Aggregate(17u, (h, c) => (h * 31) + c) % 360;

    private string Draw(string key, string name, int width, int height, float hue, string title, bool logo)
    {
        var path = Path.Combine(folder, key, name + ".png");
        if (File.Exists(path))
        {
            return path;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var bitmap = new SKBitmap(width, height);
        using (var canvas = new SKCanvas(bitmap))
        {
            if (logo)
            {
                canvas.Clear(SKColors.Transparent);
                using var font = new SKFont(SKTypeface.FromFamilyName(null, SKFontStyle.Bold), height * 0.42f);
                using var outline = new SKPaint
                {
                    Color = SKColor.FromHsl(hue, 70, 18),
                    IsAntialias = true,
                    Style = SKPaintStyle.Stroke,
                    StrokeWidth = height * 0.05f
                };
                using var fill = new SKPaint { Color = SKColor.FromHsl((hue + 30) % 360, 90, 88), IsAntialias = true };
                var text = title.ToUpperInvariant();
                var size = font.MeasureText(text);
                if (size > width * 0.95f)
                {
                    font.Size *= width * 0.95f / size;
                }

                canvas.DrawText(text, 4, height * 0.68f, font, outline);
                canvas.DrawText(text, 4, height * 0.68f, font, fill);
            }
            else
            {
                using var sky = new SKPaint
                {
                    Shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(0, height),
                        [SKColor.FromHsl(hue, 55, 22), SKColor.FromHsl((hue + 35) % 360, 70, 58)], SKShaderTileMode.Clamp),
                };
                canvas.DrawRect(0, 0, width, height, sky);
                using var sun = new SKPaint { Color = SKColor.FromHsl((hue + 60) % 360, 95, 80), IsAntialias = true };
                canvas.DrawCircle(width * 0.68f, height * 0.42f, Math.Min(width, height) * 0.16f, sun);
                for (var layer = 0; layer < 3; layer++)
                {
                    using var hill = new SKPaint { Color = SKColor.FromHsl(hue, 45, 14 + (layer * 6)), IsAntialias = true };
                    using var shape = new SKPath();
                    var baseY = height * (0.62f + (layer * 0.12f));
                    shape.MoveTo(0, height);
                    for (var x = 0; x <= width; x += Math.Max(8, width / 24))
                    {
                        shape.LineTo(x, baseY - (float)(Math.Sin((x * (0.008 + (layer * 0.004))) + layer) * height * 0.06));
                    }

                    shape.LineTo(width, height);
                    shape.Close();
                    canvas.DrawPath(shape, hill);
                }
            }
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, data.ToArray());
        return path;
    }
}
