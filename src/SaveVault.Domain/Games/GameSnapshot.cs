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
    IReadOnlyList<string> Tags)
{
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
public sealed record GameBackupResult(GameSnapshot Snapshot, bool Unchanged, long NewBytesStored);

/// <summary>The outcome of restoring a snapshot: the safety snapshot taken first, and what was written.</summary>
public sealed record GameRestoreResult(GameSnapshot? SafetySnapshot, int Written, int Unchanged, int Deleted);
