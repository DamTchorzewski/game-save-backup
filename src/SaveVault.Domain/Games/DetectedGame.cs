namespace SaveVault.Domain.Games;

/// <summary>A file or folder that holds a game's saves or settings. Folders are backed up with everything in them.</summary>
public sealed record SaveLocation(string Path, SaveKind Kind, bool IsDirectory);

/// <summary>
/// A game SaveVault can back up: installed (<see cref="Installation"/> set), or not installed any more but with saves
/// left on disk, or added by the user.
/// </summary>
public sealed record DetectedGame(string Title, InstalledGame? Installation, IReadOnlyList<SaveLocation> Locations)
{
    public bool HasSaves => Locations.Count > 0;
}
