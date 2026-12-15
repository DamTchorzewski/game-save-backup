using SaveVault.Application.Games;

namespace SaveVault.Infrastructure.Games.Launchers;

/// <summary>
/// Where each launcher keeps its data on this machine: every known install location (native, Flatpak, registry), in
/// the order they are tried. Tests build one that points into a fixture folder, which runs every detector on any OS.
/// </summary>
public sealed record LauncherLocations(
    IReadOnlyList<string> SteamRoots,
    IReadOnlyList<string> EpicManifestFolders,
    IReadOnlyList<string> HeroicConfigFolders,
    IReadOnlyList<string> LegendaryConfigFolders,
    IReadOnlyList<string> LutrisDataFolders,
    IReadOnlyList<string> LutrisConfigFolders,
    IReadOnlyList<string>? EaLibraryFolders = null,
    IReadOnlyList<string>? XboxLibraryFolders = null,
    IReadOnlyList<string>? GalaxyFolders = null)
{
    /// <summary>GOG Galaxy's data folder (<c>storage/galaxy-2.0.db</c>, <c>webcache</c>): game art only.</summary>
    public IReadOnlyList<string> Galaxy => GalaxyFolders ?? [];

    public IReadOnlyList<string> EaLibraries => EaLibraryFolders ?? [];

    public IReadOnlyList<string> XboxLibraries => XboxLibraryFolders ?? [];

    public static LauncherLocations ForCurrentUser(IWindowsRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (OperatingSystem.IsWindows())
        {
            var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            return new LauncherLocations(
                SteamRoots: Existing(
                    registry.GetString(RegistryHive.CurrentUser, @"Software\Valve\Steam", "SteamPath"),
                    registry.GetString(RegistryHive.LocalMachine, @"SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath"),
                    Path.Combine(programFilesX86, "Steam")),
                EpicManifestFolders: Existing(Path.Combine(programData, "Epic", "EpicGamesLauncher", "Data", "Manifests")),
                HeroicConfigFolders: Existing(Path.Combine(appData, "heroic")),
                LegendaryConfigFolders: Existing(Path.Combine(home, ".config", "legendary")),
                LutrisDataFolders: [],
                LutrisConfigFolders: [],
                EaLibraryFolders: Existing([
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "EA Games"),
                    .. EaDetector.DownloadFolders(Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Electronic Arts", "EA Desktop")),
                ]),
                XboxLibraryFolders: Existing([.. XboxDetector.LibraryFolders()]),
                GalaxyFolders: Existing(Path.Combine(programData, "GOG.com", "Galaxy")));
        }

        var xdgData = Environment.GetEnvironmentVariable("XDG_DATA_HOME") is { Length: > 0 } d
            ? d
            : Path.Combine(home, ".local", "share");
        var xdgConfig = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") is { Length: > 0 } c
            ? c
            : Path.Combine(home, ".config");
        var flatpak = Path.Combine(home, ".var", "app");
        return new LauncherLocations(
            SteamRoots: Existing(
                Path.Combine(home, ".steam", "steam"),
                Path.Combine(xdgData, "Steam"),
                Path.Combine(home, ".steam", "root"),
                Path.Combine(flatpak, "com.valvesoftware.Steam", ".local", "share", "Steam"),
                Path.Combine(flatpak, "com.valvesoftware.Steam", "data", "Steam")),
            EpicManifestFolders: [],
            HeroicConfigFolders: Existing(
                Path.Combine(xdgConfig, "heroic"),
                Path.Combine(flatpak, "com.heroicgameslauncher.hgl", "config", "heroic")),
            LegendaryConfigFolders: Existing(Path.Combine(xdgConfig, "legendary")),
            LutrisDataFolders: Existing(
                Path.Combine(xdgData, "lutris"),
                Path.Combine(flatpak, "net.lutris.Lutris", "data", "lutris")),
            LutrisConfigFolders: Existing(
                Path.Combine(xdgConfig, "lutris"),
                Path.Combine(flatpak, "net.lutris.Lutris", "config", "lutris")));
    }

    /// <summary>The folders that exist, each once even when reached through a link (~/.steam/steam).</summary>
    internal static IReadOnlyList<string> Existing(params string?[] candidates)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(OperatingSystem.IsWindows()
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal);
        foreach (var candidate in candidates)
        {
            if (string.IsNullOrEmpty(candidate) || !Directory.Exists(candidate))
            {
                continue;
            }

            if (seen.Add(RealPath(candidate)))
            {
                result.Add(PathText.Normalize(Path.GetFullPath(candidate)));
            }
        }

        return result;
    }

    /// <summary>The path with every link in it followed, so two routes to one folder compare equal.</summary>
    internal static string RealPath(string path)
    {
        var full = Path.GetFullPath(path);
        try
        {
            var info = new DirectoryInfo(full);
            var target = info.ResolveLinkTarget(returnFinalTarget: true);
            if (target is not null)
            {
                return PathText.Normalize(target.FullName);
            }

            return info.Parent is null
                ? PathText.Normalize(full)
                : PathText.Join(RealPath(info.Parent.FullName), info.Name);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return PathText.Normalize(full);
        }
    }
}
