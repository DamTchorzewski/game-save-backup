using System.Text.Json;

using SaveVault.Application.Games;
using SaveVault.Domain.Games;

namespace SaveVault.Infrastructure.Games.Launchers;

/// <summary>
/// Heroic Games Launcher (Epic through Legendary, GOG) and a standalone Legendary:
/// <list type="bullet">
/// <item><c>legendaryConfig/legendary/installed.json</c> (and <c>~/.config/legendary/installed.json</c>): Epic games;</item>
/// <item><c>gog_store/installed.json</c>: GOG games;</item>
/// <item><c>GamesConfig/&lt;app&gt;.json</c>: the Wine or Proton prefix of each game on Linux.</item>
/// </list>
/// </summary>
public sealed class HeroicDetector(LauncherLocations locations) : ILauncherDetector
{
    public string Name => "Heroic";

    public Task<IReadOnlyList<InstalledGame>> DetectAsync(CancellationToken cancellationToken)
    {
        var games = new Dictionary<string, InstalledGame>(StringComparer.Ordinal);
        var legendaryFiles = locations.HeroicConfigFolders
            .Select(c => (Config: (string?)c, File: Path.Combine(c, "legendaryConfig", "legendary", "installed.json")))
            .Concat(locations.LegendaryConfigFolders.Select(c => ((string?)null, Path.Combine(c, "installed.json"))));

        foreach (var (config, file) in legendaryFiles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var game in ReadLegendary(file, config))
            {
                games.TryAdd("epic:" + game.StoreGameId, game);
            }
        }

        foreach (var config in locations.HeroicConfigFolders)
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var game in ReadGog(config))
            {
                games.TryAdd("gog:" + game.StoreGameId, game);
            }
        }

        return Task.FromResult<IReadOnlyList<InstalledGame>>([.. games.Values]);
    }

    private static IEnumerable<InstalledGame> ReadLegendary(string file, string? heroicConfig)
    {
        using var document = Load(file);
        if (document?.RootElement.ValueKind != JsonValueKind.Object)
        {
            yield break;
        }

        foreach (var app in document.RootElement.EnumerateObject())
        {
            var path = EpicDetector.Text(app.Value, "install_path");
            if (string.IsNullOrEmpty(path))
            {
                continue;
            }

            var install = PathText.Normalize(path);
            yield return new InstalledGame(
                EpicDetector.Text(app.Value, "title") ?? app.Name, Store.Epic, "Heroic",
                EpicDetector.Text(app.Value, "app_name") ?? app.Name, install, EpicDetector.Parent(install),
                Prefix(heroicConfig, app.Name, EpicDetector.Text(app.Value, "platform")));
        }
    }

    private static IEnumerable<InstalledGame> ReadGog(string config)
    {
        using var document = Load(Path.Combine(config, "gog_store", "installed.json"));
        if (document is null || !document.RootElement.TryGetProperty("installed", out var installed)
                             || installed.ValueKind != JsonValueKind.Array)
        {
            yield break;
        }

        foreach (var entry in installed.EnumerateArray())
        {
            var id = EpicDetector.Text(entry, "appName");
            var path = EpicDetector.Text(entry, "install_path");
            if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(path))
            {
                continue;
            }

            var install = PathText.Normalize(path);
            yield return new InstalledGame(
                EpicDetector.Text(entry, "title") ?? install.Split('/')[^1], Store.Gog, "Heroic", id, install,
                EpicDetector.Parent(install), Prefix(config, id, EpicDetector.Text(entry, "platform")));
        }
    }

    /// <summary>The prefix of a Windows game from <c>GamesConfig/&lt;app&gt;.json</c>, if it exists on disk.</summary>
    private static string? Prefix(string? config, string app, string? platform)
    {
        if (config is null || !string.Equals(platform, "windows", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        using var document = Load(Path.Combine(config, "GamesConfig", app + ".json"));
        if (document is null || !document.RootElement.TryGetProperty(app, out var settings))
        {
            return null;
        }

        var prefix = EpicDetector.Text(settings, "winePrefix");
        if (string.IsNullOrEmpty(prefix))
        {
            return null;
        }

        // A Proton prefix keeps drive_c one level down, in pfx/.
        foreach (var candidate in new[] { Path.Combine(prefix, "pfx"), prefix })
        {
            if (Directory.Exists(Path.Combine(candidate, "drive_c")))
            {
                return PathText.Normalize(candidate);
            }
        }

        return null;
    }

    private static JsonDocument? Load(string file)
    {
        if (!File.Exists(file))
        {
            return null;
        }

        try
        {
            return JsonDocument.Parse(File.ReadAllText(file),
                new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"{file} is not valid JSON: {ex.Message}", ex);
        }
    }
}
