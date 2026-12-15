using SaveVault.Domain.Guard;

namespace SaveVault.Domain.Games;

/// <summary>Why a snapshot was taken.</summary>
public enum SnapshotReason
{
    /// <summary>The user asked for it.</summary>
    Manual,

    /// <summary>Taken automatically right before a restore, so the restore can be undone.</summary>
    Safety,

    /// <summary>Taken by a schedule or after the game closed.</summary>
    Automatic,
}

/// <summary>One backup of a game's saves, as the app shows it.</summary>
public sealed record GameSnapshot(
    string Id,
    DateTimeOffset Time,
    int Files,
    long Size,
    SnapshotReason Reason,
    IReadOnlyList<string> Tags,
    GuardVerdict Guard = GuardVerdict.Unchecked,
    IReadOnlyList<GuardFinding>? Findings = null,
    string Profile = GameProfile.Default)
{
    public IReadOnlyList<GuardFinding> GuardFindings => Findings ?? [];

    /// <summary>Counts as a good point to go back to: not flagged, or flagged and accepted by the user.</summary>
    public bool IsTrusted => Guard != GuardVerdict.Suspicious;

    /// <summary>The first 8 characters of the id, enough to name it in the UI and the CLI.</summary>
    public string ShortId => Id.Length > 8 ? Id[..8] : Id;
}

public enum ChangeType
{
    Added,
    Modified,
    Removed,
}

/// <summary>One file that differs between two snapshots (or a snapshot and the files on disk now).</summary>
public sealed record FileDifference(string Path, ChangeType Change, long OldSize, long NewSize);

/// <summary>The outcome of backing up a game.</summary>
/// <summary>
/// A named line of saves of one game ("Main", "Modded", "Before the boss"). Every snapshot belongs to one profile; the
/// live save belongs to the active one.
/// </summary>
public sealed record GameProfile(string Name, int Snapshots, DateTimeOffset? Latest, bool IsActive)
{
    public const string Default = "Main";

    public const int MaxNameLength = 40;

    /// <summary>A usable profile name, trimmed; null when it is empty, too long or has control characters.</summary>
    public static string? Clean(string? name)
    {
        var trimmed = name?.Trim();
        return string.IsNullOrEmpty(trimmed) || trimmed.Length > MaxNameLength || trimmed.Any(char.IsControl)
            ? null
            : trimmed;
    }
}

/// <summary>A switch of profiles: the live save kept in the old profile, and the snapshot of the new one put back.</summary>
public sealed record ProfileSwitchResult(GameSnapshot? Kept, GameSnapshot Restored);

public sealed record GameBackupResult(GameSnapshot Snapshot, bool Unchanged, long NewBytesStored);

/// <summary>The outcome of restoring a snapshot: the safety snapshot taken first, and what was written.</summary>
public sealed record GameRestoreResult(GameSnapshot? SafetySnapshot, int Written, int Unchanged, int Deleted);

/// <summary>What versions cost: every version in full (<see cref="Logical"/>) against bytes on disk.</summary>
public sealed record StorageFootprint(long Logical, long Stored)
{
    public static StorageFootprint Empty { get; } = new(0, 0);

    /// <summary>The share saved by deduplication and compression, 0 to 1.</summary>
    public double Saved => Logical == 0 ? 0 : Math.Max(0, 1 - ((double)Stored / Logical));
}

/// <summary>The whole vault, for the storage page.</summary>
public sealed record VaultSummary(string Location, bool Exists, int Snapshots, int Games, StorageFootprint Footprint,
    long PackBytes);

/// <summary>The result of an integrity check.</summary>
public sealed record IntegrityReport(bool Healthy, int Snapshots, int Chunks, IReadOnlyList<string> Errors,
    IReadOnlyList<string> Warnings);

/// <summary>The result of removing data no snapshot uses.</summary>
public sealed record CleanupResult(int PacksDeleted, int PacksRewritten, long BytesFreed);

/// <summary>A suspicious (or accepted) snapshot, for the Corruption Guard page.</summary>
public sealed record GuardEvent(string GameKey, string Title, GameSnapshot Snapshot);
