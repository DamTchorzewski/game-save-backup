using SaveVault.Application.Games;
using SaveVault.Domain.Games;

namespace SaveVault.Infrastructure.Games.Launchers;

/// <summary>
/// Ubisoft Connect on Windows: each installed game is a key
/// <c>HKLM\SOFTWARE\WOW6432Node\Ubisoft\Launcher\Installs\&lt;game id&gt;</c> with <c>InstallDir</c>. The launcher's own
/// folder (value <c>InstallDir</c> of the Launcher key) is the root that holds <c>savegames</c>.
/// </summary>
public sealed class UbisoftDetector(IWindowsRegistry registry) : ILauncherDetector
{
    internal const string LauncherKey = @"SOFTWARE\WOW6432Node\Ubisoft\Launcher";
    internal const string InstallsKey = LauncherKey + @"\Installs";

    public string Name => "Ubisoft Connect";

    public Task<IReadOnlyList<InstalledGame>> DetectAsync(CancellationToken cancellationToken)
    {
        var games = new List<InstalledGame>();
        var launcher = registry.GetString(RegistryHive.LocalMachine, LauncherKey, "InstallDir");
        var root = string.IsNullOrEmpty(launcher) ? null : PathText.Normalize(launcher);
        foreach (var id in registry.GetSubKeyNames(RegistryHive.LocalMachine, InstallsKey))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var path = registry.GetString(RegistryHive.LocalMachine, InstallsKey + "\\" + id, "InstallDir");
            if (string.IsNullOrEmpty(path) || !Directory.Exists(path))
            {
                continue;
            }

            var install = PathText.Normalize(path).TrimEnd('/');
            var folder = install.Split('/')[^1];
            games.Add(new InstalledGame(folder, Store.Ubisoft, Name, id, install, Root: root));
        }

        return Task.FromResult<IReadOnlyList<InstalledGame>>(games);
    }
}
