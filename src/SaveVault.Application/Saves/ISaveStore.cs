using SaveVault.Domain.Games;

namespace SaveVault.Application.Saves;

/// <summary>The key of a game's history: the same game found again later, by any launcher, maps to the same key.</summary>
public static class GameKey
{
    public static string Of(string title) => Games.Manifest.NormalizeTitle(title);

    public static string Of(DetectedGame game)
    {
        ArgumentNullException.ThrowIfNull(game);
        return Of(game.Title);
    }
}

/// <summary>
/// The backups of games: one history per game, kept in the chunk store. Implementations never overwrite live files
/// without taking a safety snapshot of them first.
/// </summary>
public interface ISaveStore
{
    /// <summary>Snapshots every save location of the game; nothing is written when nothing changed since the last one.</summary>
    Task<GameBackupResult> BackupAsync(DetectedGame game, SnapshotReason reason, CancellationToken cancellationToken);

    /// <summary>The game's snapshots, newest first.</summary>
    Task<IReadOnlyList<GameSnapshot>> ListAsync(string gameKey, CancellationToken cancellationToken);

    /// <summary>The latest snapshot of every game that has one, by game key.</summary>
    Task<IReadOnlyDictionary<string, GameSnapshot>> LatestAsync(CancellationToken cancellationToken);

    /// <summary>What changed from <paramref name="olderId"/> (null: nothing) to <paramref name="newerId"/>.</summary>
    Task<IReadOnlyList<FileDifference>> DiffAsync(string? olderId, string newerId, CancellationToken cancellationToken);

    /// <summary>
    /// Puts the snapshot's files back where they were backed up from: takes a safety snapshot of the current files,
    /// then swaps the snapshot in as one transaction (files the snapshot does not have are removed from its folders).
    /// </summary>
    Task<GameRestoreResult> RestoreAsync(DetectedGame game, string snapshotId, CancellationToken cancellationToken);

    /// <summary>What the game's history costs on disk.</summary>
    Task<StorageFootprint> FootprintAsync(string gameKey, CancellationToken cancellationToken);

    /// <summary>The whole vault: size, snapshots, games.</summary>
    Task<VaultSummary> SummaryAsync(CancellationToken cancellationToken);

    /// <summary>Verifies the vault; with <paramref name="readData"/> every chunk is read and hashed.</summary>
    Task<IntegrityReport> CheckAsync(bool readData, CancellationToken cancellationToken);

    /// <summary>Removes data no snapshot uses any more.</summary>
    Task<CleanupResult> CleanupAsync(CancellationToken cancellationToken);

    /// <summary>Snapshots the Corruption Guard flagged (and those the user accepted since), newest first.</summary>
    Task<IReadOnlyList<GuardEvent>> GuardEventsAsync(CancellationToken cancellationToken);

    /// <summary>Marks a flagged snapshot as good: it counts as the last good one again.</summary>
    Task AcceptAsync(string snapshotId, CancellationToken cancellationToken);

    /// <summary>The game's profiles, the active one marked; "Main" when it has none yet.</summary>
    Task<IReadOnlyList<GameProfile>> ProfilesAsync(string gameKey, CancellationToken cancellationToken);

    /// <summary>A new profile that starts as a copy of the live save, and becomes the active one.</summary>
    Task<GameSnapshot> CreateProfileAsync(DetectedGame game, string name, CancellationToken cancellationToken);

    /// <summary>
    /// A new profile that starts at one of the game's snapshots (a fork of the version tree). The save on disk and the
    /// active profile stay as they are; switching to the new profile puts the fork's files back.
    /// </summary>
    Task<GameSnapshot> ForkProfileAsync(string gameKey, string snapshotId, string name,
        CancellationToken cancellationToken);

    /// <summary>
    /// Keeps the live save in the active profile, then puts back the newest good snapshot of the other one, in one
    /// journaled step that a crash cannot leave half done.
    /// </summary>
    Task<ProfileSwitchResult> SwitchProfileAsync(DetectedGame game, string name, CancellationToken cancellationToken);

    /// <summary>Gives a profile another name, on every snapshot of it (and in the cloud copy at the next sync).</summary>
    Task RenameProfileAsync(string gameKey, string name, string newName, CancellationToken cancellationToken);

    /// <summary>Forgets every snapshot of a profile that is not the active one; returns how many.</summary>
    Task<int> DeleteProfileAsync(string gameKey, string name, CancellationToken cancellationToken);

    /// <summary>Which snapshots of a profile are kept; <see cref="RetentionPolicy.KeepAll"/> unless set.</summary>
    Task<RetentionPolicy> RetentionAsync(string gameKey, string profile, CancellationToken cancellationToken);

    /// <summary>Sets a profile's retention and applies it at once; returns how many snapshots were forgotten.</summary>
    Task<int> SetRetentionAsync(string gameKey, string profile, RetentionPolicy policy,
        CancellationToken cancellationToken);
}
