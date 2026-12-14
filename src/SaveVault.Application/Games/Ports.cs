using SaveVault.Domain.Games;

namespace SaveVault.Application.Games;

/// <summary>Finds the games one launcher has installed. An absent launcher is not an error: it finds nothing.</summary>
public interface ILauncherDetector
{
    /// <summary>The launcher's name, shown in the scan report ("Steam", "Heroic", ...).</summary>
    string Name { get; }

    Task<IReadOnlyList<InstalledGame>> DetectAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Supplies the save-location manifest: the downloaded Ludusavi manifest, or nothing when it was never downloaded.
/// </summary>
public interface IManifestSource
{
    Task<Manifest> GetAsync(bool refresh, CancellationToken cancellationToken);
}

/// <summary>The user's own games and paths, in the manifest's format (custom-games.yaml).</summary>
public interface ICustomGameSource
{
    Task<IReadOnlyList<ManifestGame>> GetAsync(CancellationToken cancellationToken);
}

/// <summary>Expands a path pattern on disk. Patterns use '/' and the glob syntax of docs/game-detection.md.</summary>
public interface IPathGlobber
{
    /// <summary>The existing files and folders that match; none when the fixed part of the pattern does not exist.</summary>
    IReadOnlyList<GlobMatch> Expand(string pattern);
}

/// <summary>An existing path a pattern matched.</summary>
public sealed record GlobMatch(string Path, bool IsDirectory);
