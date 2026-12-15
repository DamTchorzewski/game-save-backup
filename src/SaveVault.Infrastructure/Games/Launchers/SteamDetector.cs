using SaveVault.Application.Games;
using SaveVault.Domain.Games;

namespace SaveVault.Infrastructure.Games.Launchers;

/// <summary>
/// Steam: every library folder from <c>steamapps/libraryfolders.vdf</c>, every installed app from its
/// <c>appmanifest_&lt;id&gt;.acf</c>; on Linux the Proton prefix in <c>steamapps/compatdata/&lt;id&gt;/pfx</c>.
/// The manifest's &lt;root&gt; is the Steam folder itself (it holds <c>userdata</c>), also for a game in another library.
/// </summary>
public sealed class SteamDetector(LauncherLocations locations) : ILauncherDetector
{
    /// <summary>Steamworks Common Redistributables; Proton and the runtimes are recognised by name.</summary>
    private const string RedistributablesId = "228980";

    public string Name => "Steam";

    public Task<IReadOnlyList<InstalledGame>> DetectAsync(CancellationToken cancellationToken)
    {
        var games = new Dictionary<string, InstalledGame>(StringComparer.Ordinal);
        foreach (var (steam, library) in Libraries())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var steamApps = Path.Combine(library, "steamapps");
            if (!Directory.Exists(steamApps))
            {
                continue;
            }

            foreach (var file in Directory.EnumerateFiles(steamApps, "appmanifest_*.acf"))
            {
                var game = ReadAppManifest(steam, library, file);
                if (game is not null)
                {
                    games.TryAdd(game.StoreGameId!, game);
                }
            }
        }

        return Task.FromResult<IReadOnlyList<InstalledGame>>([.. games.Values]);
    }

    /// <summary>Every library with the Steam folder that lists it, each library once.</summary>
    internal List<(string Steam, string Library)> Libraries()
    {
        var libraries = new List<(string, string)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var root in locations.SteamRoots)
        {
            var candidates = new List<string> { root };
            var file = Path.Combine(root, "steamapps", "libraryfolders.vdf");
            if (File.Exists(file))
            {
                var document = VdfNode.Parse(File.ReadAllText(file));
                var folders = document["libraryfolders"];
                foreach (var (key, node) in folders?.Children ?? [])
                {
                    // Current format: "0" { "path" "..." }; older format: "1" "D:\\SteamLibrary".
                    var path = node.Value ?? node.Get("path");
                    if (int.TryParse(key, out _) && !string.IsNullOrEmpty(path))
                    {
                        candidates.Add(path);
                    }
                }
            }

            foreach (var library in LauncherLocations.Existing([.. candidates]))
            {
                if (seen.Add(LauncherLocations.RealPath(library)))
                {
                    libraries.Add((PathText.Normalize(root), library));
                }
            }
        }

        return libraries;
    }

    private static InstalledGame? ReadAppManifest(string steam, string library, string file)
    {
        VdfNode state;
        try
        {
            state = VdfNode.Parse(File.ReadAllText(file))["AppState"] ?? throw new FormatException("No AppState.");
        }
        catch (FormatException)
        {
            // A half-written manifest while Steam updates the game: skip it, the next scan reads it.
            return null;
        }

        var id = state.Get("appid");
        var name = state.Get("name");
        var installDir = state.Get("installdir");
        if (id is null || string.IsNullOrEmpty(installDir) || id == RedistributablesId
            || (name ?? "").StartsWith("Proton ", StringComparison.Ordinal)
            || (name ?? "").StartsWith("Steam Linux Runtime", StringComparison.Ordinal))
        {
            return null;
        }

        var prefix = Path.Combine(library, "steamapps", "compatdata", id, "pfx");
        return new InstalledGame(
            Title: name ?? installDir,
            Store: Store.Steam,
            Launcher: "Steam",
            StoreGameId: id,
            InstallDir: PathText.Join(library, "steamapps", "common", installDir),
            Root: steam,
            WinePrefix: Directory.Exists(Path.Combine(prefix, "drive_c")) ? PathText.Normalize(prefix) : null);
    }
}
