using SaveVault.Domain.Games;

namespace SaveVault.Application.Games;

/// <summary>Whether a registry key exists, in this machine's registry or in a Wine prefix (docs/registry-saves.md).</summary>
public interface IRegistryProbe
{
    bool Exists(RegistryLocation location);
}

/// <summary>
/// Reads and writes the registry keys games keep saves in (docs/registry-saves.md). An export is the key with every
/// value and subkey below it, as text in a stable order, so an unchanged key gives the same bytes and deduplicates.
/// </summary>
public interface IRegistryStore : IRegistryProbe
{
    /// <summary>The key and everything below it; null when the key does not exist.</summary>
    byte[]? Export(RegistryLocation location);

    /// <summary>Replaces the key and everything below it with an export made by <see cref="Export"/>.</summary>
    void Import(RegistryLocation location, byte[] data);
}
