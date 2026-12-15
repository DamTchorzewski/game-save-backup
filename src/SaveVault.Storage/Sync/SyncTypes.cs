namespace SaveVault.Storage.Sync;

public sealed record SyncOptions
{
    /// <summary>
    /// Vault files that several machines change, merged as sets of lines (SaveVault's <c>guard/accepted</c>).
    /// </summary>
    public IReadOnlyList<string> MergedFiles { get; init; } = [];

    /// <summary>
    /// When a snapshot synced before is gone from the cloud, another machine pruned it: forget it here too. Packs and
    /// index files are never deleted on that ground, since a newer local snapshot may still need them.
    /// </summary>
    public bool FollowRemoteDeletes { get; init; } = true;

    public IProgress<SyncProgress>? Progress { get; init; }
}

public enum SyncPhase
{
    Listing,
    Downloading,
    Uploading,
    Deleting,
    Done,
}

public sealed record SyncProgress(SyncPhase Phase, int Done, int Total, long Bytes);

public sealed record SyncResult(int Uploaded, int Downloaded, int DeletedRemote, int ForgottenLocal, long BytesUp,
    long BytesDown, int Snapshots)
{
    public bool ChangedLocal => Downloaded > 0 || ForgottenLocal > 0;
}
