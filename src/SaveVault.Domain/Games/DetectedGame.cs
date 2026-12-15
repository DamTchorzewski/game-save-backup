namespace SaveVault.Domain.Games;

/// <summary>A file or folder that holds a game's saves or settings. Folders are backed up with everything in them.</summary>
public sealed record SaveLocation(string Path, SaveKind Kind, bool IsDirectory);

/// <summary>
/// A registry key that holds a game's saves or settings, with everything below it: <c>HKEY_CURRENT_USER/Software/...</c>.
/// <see cref="WinePrefix"/> set: the key is in that Wine or Proton prefix, not in this machine's registry.
/// </summary>
public sealed record RegistryLocation(string Key, SaveKind Kind, string? WinePrefix = null);

/// <summary>
/// A game SaveVault can back up: installed (<see cref="Installation"/> set), or not installed any more but with saves
/// left on disk, or added by the user.
/// </summary>
/// <param name="Title">The manifest's title, or the launcher's when the manifest does not know the game.</param>
/// <param name="Installation">Where the game is installed; null when it is not.</param>
/// <param name="Locations">The save files and folders that exist.</param>
/// <param name="SteamId">The game's Steam app id, from Steam or from the manifest; used for its art.</param>
/// <param name="Registry">Registry keys with saves (docs/registry-saves.md); null: none.</param>
public sealed record DetectedGame(
    string Title,
    InstalledGame? Installation,
    IReadOnlyList<SaveLocation> Locations,
    long? SteamId = null,
    IReadOnlyList<RegistryLocation>? Registry = null)
{
    public IReadOnlyList<RegistryLocation> RegistryKeys => Registry ?? [];

    public bool HasSaves => Locations.Count > 0 || RegistryKeys.Count > 0;
}
