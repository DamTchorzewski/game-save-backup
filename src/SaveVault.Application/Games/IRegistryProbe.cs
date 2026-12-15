using SaveVault.Domain.Games;

namespace SaveVault.Application.Games;

/// <summary>Whether a registry key exists, in this machine's registry or in a Wine prefix (docs/registry-saves.md).</summary>
public interface IRegistryProbe
{
    bool Exists(RegistryLocation location);
}
