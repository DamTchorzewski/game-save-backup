namespace SaveVault.Storage.Chunking;

/// <summary>
/// Size limits of the content-defined chunker. Stored in the vault's config, so every backup of one vault cuts at the
/// same places and deduplicates against the others.
/// </summary>
public sealed record ChunkerOptions(int MinSize, int AverageSize, int MaxSize)
{
    /// <summary>4 KiB / 16 KiB / 128 KiB: small enough for saves of a few hundred kilobytes (docs/benchmarks.md).</summary>
    public static ChunkerOptions Default { get; } = new(4 * 1024, 16 * 1024, 128 * 1024);

    public void Validate()
    {
        if (MinSize < 64 || !IsPowerOfTwo(AverageSize) || MinSize >= AverageSize || AverageSize >= MaxSize
            || MaxSize > 16 * 1024 * 1024)
        {
            throw new ArgumentException(
                $"Invalid chunker sizes {MinSize}/{AverageSize}/{MaxSize}: need 64 <= min < average < max <= 16 MiB "
                + "and a power-of-two average.");
        }
    }

    private static bool IsPowerOfTwo(int value) => value > 0 && (value & (value - 1)) == 0;
}
