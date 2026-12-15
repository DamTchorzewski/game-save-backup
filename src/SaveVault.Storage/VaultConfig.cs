using System.Text.Json;

using SaveVault.Storage.Chunking;
using SaveVault.Storage.Snapshots;

namespace SaveVault.Storage;

/// <summary>The vault's <c>config</c> file: format version, id and chunker sizes. Written once, at creation.</summary>
public sealed record VaultConfig
{
    public const int CurrentFormat = 1;

    public int Format { get; init; } = CurrentFormat;

    public required Guid Id { get; init; }

    public required DateTimeOffset Created { get; init; }

    public required ChunkerOptions Chunker { get; init; }

    internal byte[] Encode() => JsonSerializer.SerializeToUtf8Bytes(this, StorageJsonContext.Default.VaultConfig);

    internal static VaultConfig Decode(byte[] bytes, string path)
    {
        VaultConfig? config;
        try
        {
            config = JsonSerializer.Deserialize(bytes, StorageJsonContext.Default.VaultConfig);
        }
        catch (JsonException ex)
        {
            throw new CorruptDataException($"The vault config {path} is not valid.", ex);
        }

        if (config is null)
        {
            throw new CorruptDataException($"The vault config {path} is empty.");
        }

        if (config.Format != CurrentFormat)
        {
            throw new VaultException(
                $"The vault has format {config.Format}; this SaveVault reads format {CurrentFormat}. Update SaveVault.");
        }

        config.Chunker.Validate();
        return config;
    }
}
