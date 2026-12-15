using SaveVault.Application.Games;
using SaveVault.Domain.Games;

namespace SaveVault.Infrastructure.Games.Launchers;

/// <summary>
/// GOG on Windows: GOG Galaxy and the offline installers both register each game under
/// <c>HKLM\SOFTWARE\WOW6432Node\GOG.com\Games\&lt;product id&gt;</c> (values <c>gameName</c>, <c>path</c>,
/// <c>gameID</c>). On Linux, GOG games come through Heroic or Lutris.
/// </summary>
public sealed class GogDetector(IWindowsRegistry registry) : ILauncherDetector
{
    internal const string GamesKey = @"SOFTWARE\WOW6432Node\GOG.com\Games";

    public string Name => "GOG";

    public Task<IReadOnlyList<InstalledGame>> DetectAsync(CancellationToken cancellationToken)
    {
        var games = new List<InstalledGame>();
        foreach (var id in registry.GetSubKeyNames(RegistryHive.LocalMachine, GamesKey))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var key = GamesKey + "\\" + id;
            var path = registry.GetString(RegistryHive.LocalMachine, key, "path");
            var title = registry.GetString(RegistryHive.LocalMachine, key, "gameName");
            if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(title) || !Directory.Exists(path))
            {
                continue;
            }

            var install = PathText.Normalize(path);
            games.Add(new InstalledGame(title, Store.Gog, "GOG",
                registry.GetString(RegistryHive.LocalMachine, key, "gameID") ?? id, install,
                Root: EpicDetector.Parent(install)));
        }

        return Task.FromResult<IReadOnlyList<InstalledGame>>(games);
    }
}
