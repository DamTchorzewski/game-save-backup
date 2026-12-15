using System.Text;

using SaveVault.Domain.Games;

namespace SaveVault.Application.Games;

/// <summary>A pattern ready for the globber, with what it holds.</summary>
public sealed record ResolvedPattern(string Pattern, SaveKind Kind);

/// <summary>
/// Turns a manifest entry into glob patterns for this machine: picks the rules whose `when` matches, fills in the
/// placeholders and maps Windows rules into the Wine or Proton prefix of a game that runs in one (docs/game-detection.md).
/// </summary>
public sealed class SavePathResolver(SystemFolders host)
{
    private const string AnyUser = "*";

    public SystemFolders Host { get; } = host ?? throw new ArgumentNullException(nameof(host));

    public IReadOnlyList<ResolvedPattern> Resolve(ManifestGame game, InstalledGame? install)
    {
        ArgumentNullException.ThrowIfNull(game);
        var systems = new List<SystemFolders> { Host };
        if (Host.Os == HostOs.Linux && install?.WinePrefix is { } prefix)
        {
            systems.Add(SystemFolders.ForWinePrefix(prefix, PrefixUser(install)));
        }

        var patterns = new List<ResolvedPattern>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var rule in game.Files)
        {
            foreach (var system in systems)
            {
                if (!Applies(rule, system.Os, install))
                {
                    continue;
                }

                var pattern = Substitute(rule.Pattern, game, install, system);
                if (pattern is not null && seen.Add(pattern))
                {
                    patterns.Add(new ResolvedPattern(pattern,
                        rule.Kinds.Count == 0 || rule.Kinds.Contains(SaveKind.Save) ? SaveKind.Save : SaveKind.Config));
                }
            }
        }

        return patterns;
    }

    /// <summary>
    /// The registry keys of an entry's <c>registry</c> rules that apply here: this machine's registry on Windows, the
    /// game's Wine or Proton prefix on Linux. Keys with placeholders are left out (none is defined for keys).
    /// </summary>
    public IReadOnlyList<RegistryLocation> ResolveRegistry(ManifestGame game, InstalledGame? install)
    {
        ArgumentNullException.ThrowIfNull(game);
        string? prefix = null;
        if (Host.Os != HostOs.Windows)
        {
            if (install?.WinePrefix is not { } winePrefix)
            {
                return [];
            }

            prefix = winePrefix;
        }

        var keys = new List<RegistryLocation>();
        foreach (var rule in game.RegistryRules)
        {
            if (rule.Pattern.Contains('<', StringComparison.Ordinal) || !Applies(rule, HostOs.Windows, install))
            {
                continue;
            }

            var key = rule.Pattern.Trim('/');
            if (keys.All(k => !string.Equals(k.Key, key, StringComparison.OrdinalIgnoreCase)))
            {
                keys.Add(new RegistryLocation(key,
                    rule.Kinds.Count == 0 || rule.Kinds.Contains(SaveKind.Save) ? SaveKind.Save : SaveKind.Config,
                    prefix));
            }
        }

        return keys;
    }

    /// <summary>Proton prefixes use the user "steamuser"; Wine prefixes the OS user.</summary>
    private string PrefixUser(InstalledGame install) =>
        install.Launcher == "Steam" || install.WinePrefix!.EndsWith("/pfx", StringComparison.Ordinal)
            ? "steamuser"
            : Host.OsUserName;

    private static bool Applies(ManifestPath rule, HostOs os, InstalledGame? install)
    {
        if (rule.When.Count == 0)
        {
            return true;
        }

        return rule.When.Any(c => !c.UnknownValue
                                  && (c.Os is null || c.Os == os)
                                  && (c.Store is null || install is null || c.Store == install.Store));
    }

    /// <summary>The pattern with every placeholder filled in, or null when one has no value on this system.</summary>
    internal static string? Substitute(string raw, ManifestGame game, InstalledGame? install, SystemFolders system)
    {
        var text = PathText.Normalize(raw);
        var result = new StringBuilder(text.Length + 64);
        var i = 0;
        if (text.Length >= 2 && char.IsAsciiLetter(text[0]) && text[1] == ':')
        {
            // An absolute Windows path: as it is on Windows; inside a prefix only drive C exists, as drive_c.
            if (system.Os != HostOs.Windows)
            {
                return null;
            }

            if (system.DriveC is { } driveC)
            {
                if (char.ToUpperInvariant(text[0]) != 'C')
                {
                    return null;
                }

                result.Append(Escape(driveC));
                i = 2;
            }
        }

        while (i < text.Length)
        {
            if (text[i] != '<')
            {
                result.Append(text[i]);
                i++;
                continue;
            }

            var end = text.IndexOf('>', i);
            if (end < 0)
            {
                return null;
            }

            var value = Placeholder(text[(i + 1)..end], game, install, system);
            if (value is null)
            {
                return null;
            }

            result.Append(value);
            i = end + 1;
        }

        var pattern = result.ToString();
        return IsAbsolute(pattern) ? pattern : null;
    }

    private static bool IsAbsolute(string pattern) =>
        pattern.StartsWith('/') || (pattern.Length >= 3 && char.IsAsciiLetter(pattern[0]) && pattern[1] == ':'
                                    && pattern[2] == '/');

    /// <summary>A placeholder's value, already escaped for the globber; null when it has none here.</summary>
    private static string? Placeholder(string name, ManifestGame game, InstalledGame? install, SystemFolders system) =>
        name switch
        {
            "root" => Escape(install?.Root),
            "game" => Escape(install?.FolderName ?? (game.InstallDirs.Count > 0 ? game.InstallDirs[0] : game.Title)),
            "base" => Escape(install?.InstallDir),
            "home" => Escape(system.Home),
            "storeUserId" => AnyUser,
            "storeGameId" => Escape(install?.StoreGameId),
            "osUserName" => Escape(system.OsUserName),
            "winAppData" => Escape(system.WinAppData),
            "winLocalAppData" => Escape(system.WinLocalAppData),
            "winLocalAppDataLow" => Escape(system.WinLocalAppDataLow),
            "winDocuments" => Escape(system.WinDocuments),
            "winPublic" => Escape(system.WinPublic),
            "winProgramData" => Escape(system.WinProgramData),
            "winDir" => Escape(system.WinDir),
            "xdgData" => Escape(system.XdgData),
            "xdgConfig" => Escape(system.XdgConfig),
            _ => null,
        };

    /// <summary>A literal value inside a pattern: glob characters become one-character classes.</summary>
    public static string? Escape(string? value)
    {
        if (value is null)
        {
            return null;
        }

        var builder = new StringBuilder(value.Length);
        foreach (var c in PathText.Normalize(value))
        {
            _ = c is '*' or '?' or '[' or ']' ? builder.Append('[').Append(c).Append(']') : builder.Append(c);
        }

        return builder.ToString();
    }
}
