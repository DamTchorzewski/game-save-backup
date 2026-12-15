using SaveVault.Domain.Games;

namespace SaveVault.Application.Games;

/// <summary>
/// The user folders the manifest's placeholders stand for, on one system: the real OS, or the Windows inside a Wine or
/// Proton prefix. Paths use '/'. A folder that does not exist on this system is null and its rules are skipped.
/// <see cref="DriveC"/> is set only inside a prefix, where "C:/" is the folder <c>drive_c</c>.
/// </summary>
public sealed record SystemFolders(
    HostOs Os,
    string Home,
    string OsUserName,
    string? WinAppData = null,
    string? WinLocalAppData = null,
    string? WinLocalAppDataLow = null,
    string? WinDocuments = null,
    string? WinPublic = null,
    string? WinProgramData = null,
    string? WinDir = null,
    string? XdgData = null,
    string? XdgConfig = null,
    string? DriveC = null)
{
    /// <summary>The Windows folders inside a prefix: Proton's user is <c>steamuser</c>, Wine's is the OS user.</summary>
    public static SystemFolders ForWinePrefix(string prefix, string prefixUser)
    {
        ArgumentException.ThrowIfNullOrEmpty(prefix);
        ArgumentException.ThrowIfNullOrEmpty(prefixUser);
        var drive = PathText.Join(prefix, "drive_c");
        var home = PathText.Join(drive, "users", prefixUser);
        return new SystemFolders(
            HostOs.Windows,
            home,
            prefixUser,
            WinAppData: PathText.Join(home, "AppData", "Roaming"),
            WinLocalAppData: PathText.Join(home, "AppData", "Local"),
            WinLocalAppDataLow: PathText.Join(home, "AppData", "LocalLow"),
            WinDocuments: PathText.Join(home, "Documents"),
            WinPublic: PathText.Join(drive, "users", "Public"),
            WinProgramData: PathText.Join(drive, "ProgramData"),
            WinDir: PathText.Join(drive, "windows"),
            DriveC: drive);
    }
}

/// <summary>Path text with '/' as the separator on every OS (Windows accepts it too).</summary>
public static class PathText
{
    public static string Normalize(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var normalized = path.Replace('\\', '/');
        if (normalized.Length >= 2 && normalized[1] == ':' && char.IsAsciiLetterLower(normalized[0]))
        {
            // The registry often stores "c:/program files (x86)/steam"; one spelling of the drive keeps paths comparable.
            normalized = char.ToUpperInvariant(normalized[0]) + normalized[1..];
        }

        while (normalized.Contains("//", StringComparison.Ordinal) && !normalized.StartsWith("//", StringComparison.Ordinal))
        {
            normalized = normalized.Replace("//", "/", StringComparison.Ordinal);
        }

        return normalized.Length > 1 && normalized.EndsWith('/') && !normalized.EndsWith(":/", StringComparison.Ordinal)
            ? normalized.TrimEnd('/')
            : normalized;
    }

    public static string Join(string first, params string[] rest)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(rest);
        var result = Normalize(first).TrimEnd('/');
        foreach (var part in rest)
        {
            result += "/" + Normalize(part).Trim('/');
        }

        return result;
    }
}
