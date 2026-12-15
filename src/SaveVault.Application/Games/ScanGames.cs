using Microsoft.Extensions.Logging;

using SaveVault.Domain.Games;

namespace SaveVault.Application.Games;

/// <summary>What a scan found, and what it could not look at.</summary>
public sealed record ScanResult(
    IReadOnlyList<DetectedGame> Games,
    IReadOnlyList<string> Problems,
    int ManifestGames,
    TimeSpan Duration);

/// <summary>Runs a scan; the port the UI depends on, so it can be tested with a fixed result.</summary>
public interface IGameScanner
{
    Task<ScanResult> RunAsync(ScanOptions options, CancellationToken cancellationToken);
}

/// <summary>Options of one scan.</summary>
public sealed record ScanOptions(bool RefreshManifest = false, bool IncludeUninstalled = true);

/// <summary>
/// Finds every game with saves on this machine: the games the launchers report, matched to the manifest; the user's
/// custom games; and, when asked, manifest games that are not installed any more but left saves behind.
/// </summary>
public sealed partial class ScanGames(
    IEnumerable<ILauncherDetector> detectors,
    IManifestSource manifest,
    ICustomGameSource customGames,
    IPathGlobber globber,
    SavePathResolver resolver,
    ILogger<ScanGames> logger,
    IRegistryProbe? registry = null) : IGameScanner
{
    private readonly IReadOnlyList<ILauncherDetector> _detectors = [.. detectors];

    public async Task<ScanResult> RunAsync(ScanOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        var started = DateTimeOffset.UtcNow;
        var problems = new List<string>();

        var loaded = await manifest.GetAsync(options.RefreshManifest, cancellationToken).ConfigureAwait(false);
        var custom = await customGames.GetAsync(cancellationToken).ConfigureAwait(false);
        var installs = new List<InstalledGame>();
        foreach (var detector in _detectors)
        {
            try
            {
                installs.AddRange(await detector.DetectAsync(cancellationToken).ConfigureAwait(false));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException
                                           or InvalidDataException)
            {
                // One broken launcher must not hide the games of the others.
                LogDetectorFailed(logger, detector.Name, ex);
                problems.Add($"{detector.Name}: {ex.Message}");
            }
        }

        var games = new Dictionary<string, DetectedGame>(StringComparer.Ordinal);
        var customTitles = new HashSet<string>(custom.Select(g => Manifest.NormalizeTitle(g.Title)), StringComparer.Ordinal);
        var handled = new HashSet<ManifestGame>(ReferenceEqualityComparer.Instance);

        foreach (var install in installs)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var entry = loaded.Find(install);
            if (entry is not null && customTitles.Contains(Manifest.NormalizeTitle(entry.Title)))
            {
                continue;
            }

            if (entry is not null)
            {
                handled.Add(entry);
            }

            var title = entry?.Title ?? install.Title;
            var locations = Locate(entry, install);
            Merge(games, new DetectedGame(title, install, locations, SteamIdOf(entry, install),
                entry is null ? null : LocateRegistry(entry, install)));
        }

        foreach (var entry in custom)
        {
            // A custom game replaces the manifest's entry of the same title (the user knows better).
            var install = installs.FirstOrDefault(i => new Manifest([entry]).Find(i) is not null);
            Merge(games, new DetectedGame(entry.Title, install, Locate(entry, install), SteamIdOf(entry, install),
                LocateRegistry(entry, install)));
        }

        if (options.IncludeUninstalled)
        {
            foreach (var entry in loaded.Games)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (handled.Contains(entry) || customTitles.Contains(Manifest.NormalizeTitle(entry.Title)))
                {
                    continue;
                }

                var locations = Locate(entry, install: null);
                var keys = LocateRegistry(entry, install: null);
                if (locations.Count > 0 || keys.Count > 0)
                {
                    Merge(games, new DetectedGame(entry.Title, null, locations, SteamIdOf(entry, null), keys));
                }
            }
        }

        var result = games.Values.OrderBy(g => g.Title, StringComparer.OrdinalIgnoreCase).ToList();
        return new ScanResult(result, problems, loaded.Games.Count, DateTimeOffset.UtcNow - started);
    }

    /// <summary>The existing paths of an entry; a path inside another matched folder is left out.</summary>
    internal IReadOnlyList<SaveLocation> Locate(ManifestGame? entry, InstalledGame? install)
    {
        var found = new Dictionary<string, SaveLocation>(StringComparer.Ordinal);
        foreach (var pattern in entry is null ? [] : resolver.Resolve(entry, install))
        {
            foreach (var match in globber.Expand(pattern.Pattern))
            {
                var path = PathText.Normalize(match.Path);
                if (!found.TryGetValue(path, out var existing) || (existing.Kind == SaveKind.Config
                                                                   && pattern.Kind == SaveKind.Save))
                {
                    found[path] = new SaveLocation(path, pattern.Kind, match.IsDirectory);
                }
            }
        }

        // The Xbox app keeps saves in containers under the package's folder; the manifest does not always say so.
        if (install is { Store: Store.Microsoft, StoreGameId: { Length: > 0 } package }
            && resolver.Host.WinLocalAppData is { } local)
        {
            foreach (var match in globber.Expand(PathText.Join(local, "Packages", package + "_*", "SystemAppData", "wgs")))
            {
                var path = PathText.Normalize(match.Path);
                if (match.IsDirectory && !found.ContainsKey(path))
                {
                    found[path] = new SaveLocation(path, SaveKind.Save, IsDirectory: true);
                }
            }
        }

        var folders = found.Values.Where(l => l.IsDirectory).Select(l => l.Path + "/").ToList();
        return
        [
            .. found.Values
                .Where(l => !folders.Any(f => l.Path.StartsWith(f, StringComparison.Ordinal)))
                .OrderBy(l => l.Path, StringComparer.Ordinal),
        ];
    }

    /// <summary>The registry keys of an entry that exist here.</summary>
    internal IReadOnlyList<RegistryLocation> LocateRegistry(ManifestGame entry, InstalledGame? install) =>
        registry is null || entry.RegistryRules.Count == 0
            ? []
            : [.. resolver.ResolveRegistry(entry, install).Where(registry.Exists)];

    /// <summary>The Steam app id: Steam's own, else the manifest's (so a GOG or Epic copy gets the same art).</summary>
    internal static long? SteamIdOf(ManifestGame? entry, InstalledGame? install)
    {
        if (install is { Store: Store.Steam } && long.TryParse(install.StoreGameId, out var id))
        {
            return id;
        }

        return entry is { SteamIds.Count: > 0 } ? entry.SteamIds[0] : null;
    }

    /// <summary>
    /// Two installs of one game (Steam and GOG) stay apart; the same install reported twice is merged.
    /// </summary>
    private static void Merge(Dictionary<string, DetectedGame> games, DetectedGame game)
    {
        var key = game.Title + "\0" + (game.Installation?.Launcher ?? "") + "\0" + (game.Installation?.InstallDir ?? "");
        games[key] = games.TryGetValue(key, out var existing) && existing.Locations.Count > game.Locations.Count
            ? existing
            : game;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The {Launcher} detector failed")]
    private static partial void LogDetectorFailed(ILogger logger, string launcher, Exception exception);
}
