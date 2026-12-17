using SaveVault.Domain.Games;
using SaveVault.Infrastructure.Cloud;

namespace SaveVault.Desktop.Services;

/// <summary>Where one game's snapshots are in one place of the cloud copy.</summary>
public enum SyncCell
{
    /// <summary>The game has no snapshots: nothing to sync.</summary>
    Empty,

    /// <summary>Every snapshot of the game is there.</summary>
    Synced,

    /// <summary>Some snapshots go up at the next sync.</summary>
    Waiting,

    /// <summary>Some snapshots are not there and the last sync with the place failed.</summary>
    Failed,

    /// <summary>The place was never synced.</summary>
    Never,
}

/// <summary>The state of a game in a place, from the place's last sync (cloud.json), and its words.</summary>
public sealed record SyncCellState(SyncCell Cell, int Missing, int Total)
{
    public string Text => Cell switch
    {
        SyncCell.Empty => "No snapshots",
        SyncCell.Synced => Total == 1 ? "Synced" : $"All {Total} synced",
        SyncCell.Waiting => $"{Missing} of {Total} waiting",
        SyncCell.Failed => $"{Missing} of {Total} not synced",
        _ => "Never synced",
    };

    /// <summary>Whether a place with this status holds the snapshot.</summary>
    public static bool Holds(GameSnapshot snapshot, CloudStatus? status)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (status?.LastSuccess is not { } last)
        {
            return false;
        }

        // A status written by 1.0 has no list of snapshots: what is older than its last good sync went up.
        return status.SnapshotIds.Count == 0
            ? snapshot.Time <= last
            : status.SnapshotIds.Contains(snapshot.Id, StringComparer.Ordinal);
    }

    /// <summary>The state for these snapshots of a game in a place with this status.</summary>
    public static SyncCellState Of(IReadOnlyCollection<GameSnapshot> snapshots, CloudStatus? status)
    {
        ArgumentNullException.ThrowIfNull(snapshots);
        if (snapshots.Count == 0)
        {
            return new SyncCellState(SyncCell.Empty, 0, 0);
        }

        if (status?.LastSuccess is not { } last)
        {
            return new SyncCellState(status?.Error is null ? SyncCell.Never : SyncCell.Failed, snapshots.Count,
                snapshots.Count);
        }

        // A status written by 1.0 has no list of snapshots: what is older than its last good sync went up.
        var there = status.SnapshotIds.ToHashSet(StringComparer.Ordinal);
        var missing = there.Count == 0
            ? snapshots.Count(s => s.Time > last)
            : snapshots.Count(s => !there.Contains(s.Id));
        return new SyncCellState(missing == 0 ? SyncCell.Synced : status.Error is null ? SyncCell.Waiting : SyncCell.Failed,
            missing, snapshots.Count);
    }
}

/// <summary>Words for a place of the cloud copy.</summary>
public static class Places
{
    /// <summary>"D:\Backup\SaveVault" with the home folder shortened, or the rclone path as it is.</summary>
    public static string Name(CloudTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return target.Kind == CloudKind.Folder ? Format.Home(target.Location) : target.Location;
    }

    /// <summary>"Folder", "Google Drive", "S3"…: what kind of place, guessed from the rclone remote's name.</summary>
    public static string Kind(CloudTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (target.Kind == CloudKind.Folder)
        {
            return target.Location.StartsWith(@"\\", StringComparison.Ordinal) || target.Location.StartsWith("/mnt/", StringComparison.Ordinal)
                ? "Network folder"
                : "Folder";
        }

        var remote = target.Location.Split(':')[0].ToLowerInvariant();
        return remote switch
        {
            _ when remote.Contains("gdrive", StringComparison.Ordinal) || remote.Contains("google", StringComparison.Ordinal) => "Google Drive",
            _ when remote.Contains("onedrive", StringComparison.Ordinal) => "OneDrive",
            _ when remote.Contains("dropbox", StringComparison.Ordinal) => "Dropbox",
            _ when remote.Contains("s3", StringComparison.Ordinal) || remote.Contains("glacier", StringComparison.Ordinal) => "S3",
            _ when remote.Contains("b2", StringComparison.Ordinal) => "Backblaze B2",
            _ when remote.Contains("nas", StringComparison.Ordinal) || remote.Contains("smb", StringComparison.Ordinal) => "NAS",
            _ => "rclone remote",
        };
    }
}
