namespace SaveVault.Infrastructure.Platform;

/// <summary>Where SaveVault keeps its files on this OS (docs/architecture.md#data-locations).</summary>
public sealed record AppPaths(string Data, string Cache)
{
    public string DefaultVault => Path.Combine(Data, "vault");

    public string Logs => Path.Combine(Data, "logs");

    public string Settings => Path.Combine(Data, "settings.json");

    public string Catalog => Path.Combine(Data, "catalog.db");

    /// <summary>What the watcher tells the app (docs/watcher.md).</summary>
    public string WatcherStatus => Path.Combine(Data, "watcher.json");

    /// <summary>Held open by the running watcher, so only one runs.</summary>
    public string WatcherLock => Path.Combine(Data, "watcher.lock");

    /// <summary>The user's own games and save paths, in the Ludusavi manifest format (docs/game-detection.md).</summary>
    public string CustomGames => Path.Combine(Data, "custom-games.yaml");

    /// <summary>The last cloud sync: when, what, and the error if it failed.</summary>
    public string CloudStatus => Path.Combine(Data, "cloud.json");

    /// <summary>The cloud vault key, protected for this user (DPAPI on Windows, owner-only file on Linux).</summary>
    public string CloudKey => Path.Combine(Data, "cloud.key");

    /// <summary>Tools SaveVault downloads on first use (rclone), each in a folder named by version.</summary>
    public string Tools => Path.Combine(Data, "tools");

    /// <summary>Resized game art found or downloaded automatically; safe to delete.</summary>
    public string ArtCache => Path.Combine(Cache, "art");

    /// <summary>The user's SteamGridDB API key, protected (SecretFile).</summary>
    public string SteamGridDbKey => Path.Combine(Data, "steamgriddb.key");

    /// <summary>Art the user chose; kept with the data, not the cache.</summary>
    public string ArtChoices => Path.Combine(Data, "art");

    /// <summary>The OS locations: %APPDATA% / %LOCALAPPDATA% on Windows, the XDG folders on Linux.</summary>
    public static AppPaths ForCurrentUser()
    {
        if (OperatingSystem.IsWindows())
        {
            return new AppPaths(
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SaveVault"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SaveVault",
                    "cache"));
        }

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var data = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        var cache = Environment.GetEnvironmentVariable("XDG_CACHE_HOME");
        return new AppPaths(
            Path.Combine(string.IsNullOrEmpty(data) ? Path.Combine(home, ".local", "share") : data, "savevault"),
            Path.Combine(string.IsNullOrEmpty(cache) ? Path.Combine(home, ".cache") : cache, "savevault"));
    }
}
