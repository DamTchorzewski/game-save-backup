using SaveVault.Application.Games;
using SaveVault.Domain.Games;

namespace SaveVault.Infrastructure.Platform;

/// <summary>The manifest's placeholders on the machine SaveVault runs on.</summary>
public static class HostFolders
{
    public static SystemFolders ForCurrentUser()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (OperatingSystem.IsWindows())
        {
            return new SystemFolders(
                HostOs.Windows,
                PathText.Normalize(home),
                Environment.UserName,
                WinAppData: Folder(Environment.SpecialFolder.ApplicationData),
                WinLocalAppData: Folder(Environment.SpecialFolder.LocalApplicationData),
                WinLocalAppDataLow: PathText.Join(home, "AppData", "LocalLow"),
                WinDocuments: Folder(Environment.SpecialFolder.MyDocuments),
                WinPublic: Environment.GetEnvironmentVariable("PUBLIC") is { Length: > 0 } p
                    ? PathText.Normalize(p)
                    : null,
                WinProgramData: Folder(Environment.SpecialFolder.CommonApplicationData),
                WinDir: Folder(Environment.SpecialFolder.Windows));
        }

        return new SystemFolders(
            HostOs.Linux,
            PathText.Normalize(home),
            Environment.UserName,
            XdgData: PathText.Normalize(Environment.GetEnvironmentVariable("XDG_DATA_HOME") is { Length: > 0 } d
                ? d
                : Path.Combine(home, ".local", "share")),
            XdgConfig: PathText.Normalize(Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") is { Length: > 0 } c
                ? c
                : Path.Combine(home, ".config")));
    }

    private static string? Folder(Environment.SpecialFolder folder) =>
        Environment.GetFolderPath(folder) is { Length: > 0 } path ? PathText.Normalize(path) : null;
}
