namespace SaveVault.Domain.Games;

/// <summary>Where a game was bought or installed from. The manifest's `when.store` values map onto these.</summary>
public enum Store
{
    /// <summary>Not from a launcher SaveVault knows (a custom game, Lutris, an installer).</summary>
    Other,
    Steam,
    Epic,
    Gog,
    Microsoft,
    Ubisoft,
    Ea,
}

/// <summary>The operating systems SaveVault runs on, and the ones a manifest rule can name.</summary>
public enum HostOs
{
    Windows,
    Linux,
}

/// <summary>Whether a path holds a save or the game's settings (the manifest's tags).</summary>
public enum SaveKind
{
    Save,
    Config,
}
