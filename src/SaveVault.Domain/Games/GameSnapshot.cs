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
    /// <summary>
    /// The first snapshot of a profile that was forked from another one: the id of the snapshot it started from (in
    /// <see cref="ForkProfile"/>). Null for every other snapshot, and when that snapshot is gone.
    /// </summary>
    public string? ForkOf { get; init; }

    /// <summary>The profile <see cref="ForkOf"/> belongs to.</summary>
    public string? ForkProfile { get; init; }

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

/// <summary>
/// Which snapshots of one profile are kept (docs/profiles.md): the newest <see cref="KeepLast"/> and every one younger
/// than <see cref="KeepDays"/> days. The newest snapshot and the newest trusted one are always kept. Both null: all.
/// </summary>
public sealed record RetentionPolicy(int? KeepLast = null, int? KeepDays = null)
{
    public static RetentionPolicy KeepAll { get; } = new();

    public bool KeepsAll => KeepLast is null && KeepDays is null;

    /// <summary>The policy with numbers below 1 treated as "no limit".</summary>
    public RetentionPolicy Normalized() => new(KeepLast is > 0 ? KeepLast : null, KeepDays is > 0 ? KeepDays : null);

    /// <summary>The snapshots to forget, from a profile's history (any order).</summary>
    public IReadOnlyList<string> ToForget(IEnumerable<GameSnapshot> history, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(history);
        var policy = Normalized();
        if (policy.KeepsAll)
        {
            return [];
        }

        var newestFirst = history.OrderByDescending(s => s.Time).ThenByDescending(s => s.Id, StringComparer.Ordinal)
            .ToList();
        var keep = new HashSet<string>(StringComparer.Ordinal);
        if (newestFirst.Count > 0)
        {
            keep.Add(newestFirst[0].Id);
        }

        if (newestFirst.FirstOrDefault(s => s.IsTrusted) is { } trusted)
        {
            keep.Add(trusted.Id);
        }

        if (policy.KeepLast is { } last)
        {
            keep.UnionWith(newestFirst.Take(last).Select(s => s.Id));
        }

        if (policy.KeepDays is { } days)
        {
            var cutoff = now.AddDays(-days);
            keep.UnionWith(newestFirst.Where(s => s.Time >= cutoff).Select(s => s.Id));
        }

        return [.. newestFirst.Where(s => !keep.Contains(s.Id)).Select(s => s.Id)];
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
