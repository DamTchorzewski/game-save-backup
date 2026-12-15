using SaveVault.Domain.Games;

namespace SaveVault.Application.Games;

/// <summary>One `when` constraint of a manifest path: both parts must match; a missing part matches anything.</summary>
public sealed record ManifestCondition(HostOs? Os, Store? Store, bool UnknownValue = false);

/// <summary>A path rule of a game in the Ludusavi manifest: a pattern with placeholders, its tags and conditions.</summary>
public sealed record ManifestPath(string Pattern, IReadOnlyList<SaveKind> Kinds, IReadOnlyList<ManifestCondition> When);

/// <summary>A game entry of the Ludusavi manifest (format: docs/game-detection.md).</summary>
public sealed record ManifestGame(
    string Title,
    IReadOnlyList<ManifestPath> Files,
    IReadOnlyList<string> InstallDirs,
    IReadOnlyList<long> SteamIds,
    IReadOnlyList<long> GogIds,
    string? LutrisSlug = null,
    string? AliasOf = null,
    IReadOnlyList<ManifestPath>? Registry = null)
{
    /// <summary>The manifest's <c>registry</c> rules: keys such as <c>HKEY_CURRENT_USER/Software/Studio/Game</c>.</summary>
    public IReadOnlyList<ManifestPath> RegistryRules => Registry ?? [];
}

/// <summary>The parsed manifest with the lookups the scan needs. Built once per scan; read-only afterwards.</summary>
public sealed class Manifest
{
    private readonly Dictionary<long, ManifestGame> _bySteamId = [];
    private readonly Dictionary<long, ManifestGame> _byGogId = [];
    private readonly Dictionary<string, ManifestGame> _byLutrisSlug = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ManifestGame> _byInstallDir = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ManifestGame> _byTitle = new(StringComparer.Ordinal);

    public Manifest(IEnumerable<ManifestGame> games)
    {
        ArgumentNullException.ThrowIfNull(games);
        var all = new List<ManifestGame>();
        foreach (var game in games)
        {
            // An alias is a nickname of another entry; its other fields are ignored (manifest schema).
            if (game.AliasOf is not null)
            {
                continue;
            }

            all.Add(game);
            foreach (var id in game.SteamIds)
            {
                _bySteamId.TryAdd(id, game);
            }

            foreach (var id in game.GogIds)
            {
                _byGogId.TryAdd(id, game);
            }

            if (game.LutrisSlug is not null)
            {
                _byLutrisSlug.TryAdd(game.LutrisSlug, game);
            }

            foreach (var dir in game.InstallDirs)
            {
                _byInstallDir.TryAdd(dir, game);
            }

            _byTitle.TryAdd(NormalizeTitle(game.Title), game);
        }

        Games = all;
    }

    public static Manifest Empty { get; } = new([]);

    public IReadOnlyList<ManifestGame> Games { get; }

    /// <summary>The entry for an installed game: by store id first, then by install folder, then by title.</summary>
    public ManifestGame? Find(InstalledGame game)
    {
        ArgumentNullException.ThrowIfNull(game);
        if (long.TryParse(game.StoreGameId, out var id))
        {
            if (game.Store == Store.Steam && _bySteamId.TryGetValue(id, out var steam))
            {
                return steam;
            }

            if (game.Store == Store.Gog && _byGogId.TryGetValue(id, out var gog))
            {
                return gog;
            }
        }

        if (game.Launcher == "Lutris" && game.StoreGameId is not null
                                       && _byLutrisSlug.TryGetValue(game.StoreGameId, out var lutris))
        {
            return lutris;
        }

        if (_byInstallDir.TryGetValue(game.FolderName, out var byDir))
        {
            return byDir;
        }

        return _byTitle.GetValueOrDefault(NormalizeTitle(game.Title));
    }

    /// <summary>
    /// Titles compared without case, punctuation, trademark signs or spacing: "DOOM Eternal™" finds "Doom Eternal".
    /// </summary>
    public static string NormalizeTitle(string title)
    {
        ArgumentNullException.ThrowIfNull(title);
        var chars = new List<char>(title.Length);
        foreach (var c in title)
        {
            if (char.IsLetterOrDigit(c))
            {
                chars.Add(char.ToLowerInvariant(c));
            }
        }

        return new string([.. chars]);
    }
}
