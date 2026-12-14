namespace SaveVault.Domain.Games;

/// <summary>
/// A game a launcher says is installed. Paths are absolute and use '/' as the separator on every OS, so one value
/// works on Windows and Linux and in a Wine or Proton prefix.
/// </summary>
/// <param name="Title">The launcher's title for the game.</param>
/// <param name="Store">Which store the game comes from (decides which manifest rules apply).</param>
/// <param name="Launcher">The launcher that reported it: "Steam", "Heroic", "Lutris", ...</param>
/// <param name="StoreGameId">The store's id for the game (Steam app id, GOG product id, Epic app name, Lutris slug).</param>
/// <param name="InstallDir">The game's folder: the manifest's &lt;base&gt;.</param>
/// <param name="Root">The library folder the game is installed under: the manifest's &lt;root&gt;.</param>
/// <param name="WinePrefix">
/// On Linux, the Wine or Proton prefix the game runs in (the folder that holds <c>drive_c</c>); null for a native game.
/// </param>
public sealed record InstalledGame(
    string Title,
    Store Store,
    string Launcher,
    string? StoreGameId,
    string InstallDir,
    string? Root = null,
    string? WinePrefix = null)
{
    /// <summary>The name of the install folder: the manifest's &lt;game&gt;.</summary>
    public string FolderName => InstallDir.TrimEnd('/').Split('/')[^1];
}
