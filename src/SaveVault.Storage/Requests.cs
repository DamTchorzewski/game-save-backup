using SaveVault.Storage.Chunking;
using SaveVault.Storage.Snapshots;

namespace SaveVault.Storage;

/// <summary>Settings of a <see cref="Vault"/> instance (not stored in the vault).</summary>
public sealed record VaultOptions
{
    public TimeProvider Time { get; init; } = TimeProvider.System;

    public string Host { get; init; } = Environment.MachineName;

    /// <summary>Used only when a vault is created; an existing vault keeps the sizes in its config.</summary>
    public ChunkerOptions Chunker { get; init; } = ChunkerOptions.Default;

    public TimeSpan LockTimeout { get; init; } = TimeSpan.FromSeconds(10);

    public FaultInjector Faults { get; init; } = FaultInjector.None;
}

/// <summary>A folder to back up under a name. <see cref="Files"/> null: every file under it, recursively.</summary>
public sealed record BackupSource(string Name, string Directory, IReadOnlyList<string>? Files = null);

public sealed record BackupRequest(IReadOnlyList<BackupSource> Sources)
{
    public ContentId? Parent { get; init; }

    public IReadOnlyList<string> Tags { get; init; } = [];

    public IReadOnlyDictionary<string, string> Meta { get; init; } = new Dictionary<string, string>();

    /// <summary>When the content equals the parent's, write nothing and return the parent.</summary>
    public bool SkipIfUnchanged { get; init; }
}

public sealed record BackupResult(ContentId Id, Snapshot Snapshot, BackupStats Stats, bool Unchanged);

/// <summary>What a backup read and what it added to the vault.</summary>
public sealed record BackupStats(int Files, long BytesRead, int Chunks, int NewChunks, long NewBytesStored)
{
    /// <summary>Bytes read that were already in the vault.</summary>
    public long DeduplicatedBytes { get; init; }
}

/// <summary>
/// Where to restore one root of a snapshot. <see cref="ExtraneousFiles"/>: files under the folder that belong to the
/// save but are not in the snapshot; they are removed in the same transaction.
/// </summary>
public sealed record RestoreTarget(string Root, string Directory, IReadOnlyList<string>? ExtraneousFiles = null);

public sealed record RestoreResult(int Written, int Unchanged, int Deleted);

public sealed record PruneOptions
{
    /// <summary>A pack is rewritten when more than this share of its bytes is no longer used.</summary>
    public double RepackThreshold { get; init; } = 0.25;
}

public sealed record PruneResult(int PacksDeleted, int PacksRewritten, int OrphanPacksDeleted, long BytesFreed);

public sealed record CheckReport(
    int Snapshots,
    int Packs,
    int Chunks,
    IReadOnlyList<string> Errors,
    IReadOnlyList<string> Warnings)
{
    public bool IsHealthy => Errors.Count == 0;
}

public sealed record VaultStats(int Snapshots, int Packs, int Chunks, long PackBytes, long RawBytes);

/// <summary>Bytes of every version in full (<see cref="Logical"/>) and bytes they take on disk (<see cref="Stored"/>).</summary>
public sealed record Footprint(long Logical, long Stored)
{
    /// <summary>The share of the logical size that deduplication and compression save, 0 to 1.</summary>
    public double Saved => Logical == 0 ? 0 : Math.Max(0, 1 - ((double)Stored / Logical));
}
