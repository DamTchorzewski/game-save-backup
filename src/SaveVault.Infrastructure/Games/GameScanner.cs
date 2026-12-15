using System.Net.Http.Headers;
using System.Reflection;

using Microsoft.Extensions.Logging;

using SaveVault.Application.Games;
using SaveVault.Infrastructure.Games.Launchers;
using SaveVault.Infrastructure.Games.Manifests;
using SaveVault.Infrastructure.Platform;
using SaveVault.Infrastructure.Saves.Registry;

namespace SaveVault.Infrastructure.Games;

/// <summary>Wires the game scan for a host (CLI, desktop, watcher) with the real launchers, manifest and file system.</summary>
public static class GameScanner
{
    public static ScanGames Create(AppPaths paths, HttpClient http, ILoggerFactory loggers)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(loggers);
        var registry = new WindowsRegistry();
        var locations = LauncherLocations.ForCurrentUser(registry);
        ILauncherDetector[] detectors =
        [
            new SteamDetector(locations),
            new EpicDetector(locations),
            new GogDetector(registry),
            new HeroicDetector(locations),
            new LutrisDetector(locations),
            new UbisoftDetector(registry),
            new EaDetector(locations),
            new XboxDetector(locations),
        ];

        return new ScanGames(
            detectors,
            new ManifestClient(http, paths.Cache, TimeProvider.System, loggers.CreateLogger<ManifestClient>()),
            new CustomGameFile(paths.CustomGames),
            new FileSystemGlobber(),
            new SavePathResolver(HostFolders.ForCurrentUser()),
            loggers.CreateLogger<ScanGames>(),
            new PlatformRegistryStore());
    }

    /// <summary>An HTTP client for the manifest download: a product User-Agent and no identifier (docs/privacy.md).</summary>
    public static HttpClient CreateHttpClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
        var version = typeof(GameScanner).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion.Split('+')[0] ?? "0";
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("SaveVault", version));
        return http;
    }
}
