using System.Text.Json;

using SaveVault.Application.Games;
using SaveVault.Domain.Games;

namespace SaveVault.Infrastructure.Games.Launchers;

/// <summary>
/// The Epic Games Launcher on Windows: one JSON <c>*.item</c> file per installed game in
/// <c>%PROGRAMDATA%/Epic/EpicGamesLauncher/Data/Manifests</c>. On Linux, Epic games come through Heroic.
/// </summary>
public sealed class EpicDetector(LauncherLocations locations) : ILauncherDetector
{
    public string Name => "Epic Games";

    public Task<IReadOnlyList<InstalledGame>> DetectAsync(CancellationToken cancellationToken)
    {
        var games = new List<InstalledGame>();
        foreach (var folder in locations.EpicManifestFolders)
        {
            foreach (var file in Directory.EnumerateFiles(folder, "*.item"))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var game = Read(file);
                if (game is not null)
                {
                    games.Add(game);
                }
            }
        }

        return Task.FromResult<IReadOnlyList<InstalledGame>>(games);
    }

    private static InstalledGame? Read(string file)
    {
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(file));
            var root = document.RootElement;
            if (root.TryGetProperty("bIsIncompleteInstall", out var incomplete) && incomplete.ValueKind == JsonValueKind.True)
            {
                return null;
            }

            var location = Text(root, "InstallLocation");
            var title = Text(root, "DisplayName");
            if (string.IsNullOrEmpty(location) || string.IsNullOrEmpty(title))
            {
                return null;
            }

            var install = PathText.Normalize(location);
            return new InstalledGame(title, Store.Epic, "Epic Games", Text(root, "AppName"), install,
                Root: Parent(install));
        }
        catch (JsonException)
        {
            return null;
        }
    }

    internal static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value)
                                                  && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    internal static string? Parent(string path)
    {
        var index = path.TrimEnd('/').LastIndexOf('/');
        return index > 0 ? path[..index] : null;
    }
}
