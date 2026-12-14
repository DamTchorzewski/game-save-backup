namespace SaveVault.Storage;

/// <summary>
/// Relative paths inside a snapshot: '/'-separated, no root, no '.' or '..' segment. A snapshot is data that may come
/// from the cloud, so a restore never writes outside the target folder, whatever the snapshot says.
/// </summary>
public static class SafePath
{
    public static string Normalize(string relative)
    {
        ArgumentNullException.ThrowIfNull(relative);
        var normalized = relative.Replace('\\', '/');
        Validate(normalized);
        return normalized;
    }

    public static void Validate(string relative)
    {
        if (string.IsNullOrEmpty(relative) || relative.StartsWith('/') || Path.IsPathRooted(relative)
            || relative.Contains('\0', StringComparison.Ordinal))
        {
            throw new VaultException($"'{relative}' is not a relative path.");
        }

        // Snapshots travel between machines: a path that is rooted on Windows ("C:/...") is refused on every OS, so a
        // snapshot made on Linux can always be restored on Windows and the reverse.
        if (relative.Length >= 2 && char.IsAsciiLetter(relative[0]) && relative[1] == ':')
        {
            throw new VaultException($"'{relative}' starts with a drive letter.");
        }

        foreach (var segment in relative.Split('/'))
        {
            if (segment.Length == 0 || segment is "." or "..")
            {
                throw new VaultException($"'{relative}' has an empty, '.' or '..' segment.");
            }

            if (OperatingSystem.IsWindows() && (segment.Contains(':', StringComparison.Ordinal) || segment.EndsWith('.')
                                                || segment.EndsWith(' ')))
            {
                throw new VaultException($"'{relative}' is not a valid Windows path.");
            }
        }
    }

    /// <summary>The full path of <paramref name="relative"/> under <paramref name="directory"/>; never outside it.</summary>
    public static string Resolve(string directory, string relative)
    {
        Validate(relative);
        var root = Path.GetFullPath(directory);
        var full = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
        var prefix = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!full.StartsWith(prefix, comparison))
        {
            throw new VaultException($"'{relative}' points outside {root}.");
        }

        return full;
    }
}
