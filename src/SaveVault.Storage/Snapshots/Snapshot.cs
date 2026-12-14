namespace SaveVault.Storage.Snapshots;

/// <summary>
/// One backup: the files of one or more named roots (for SaveVault, the save locations of a game) at a point in time.
/// Immutable; named after the hash of its file.
/// </summary>
public sealed record Snapshot
{
    /// <summary>The snapshot file format version.</summary>
    public int Version { get; init; } = 1;

    public required DateTimeOffset Time { get; init; }

    public required string Host { get; init; }

    /// <summary>The snapshot this one was taken after, if the caller named one (history, diff).</summary>
    public ContentId? Parent { get; init; }

    public IReadOnlyList<string> Tags { get; init; } = [];

    /// <summary>Caller data that travels with the snapshot (game id, launcher, profile, guard verdict).</summary>
    public IReadOnlyDictionary<string, string> Meta { get; init; } = new Dictionary<string, string>();

    public required IReadOnlyList<SnapshotRoot> Roots { get; init; }

    /// <summary>Files that could not be read during the backup; the snapshot is incomplete for them.</summary>
    public IReadOnlyList<string> Warnings { get; init; } = [];

    public long TotalSize => Roots.Sum(r => r.Files.Sum(f => f.Size));

    public int FileCount => Roots.Sum(r => r.Files.Count);

    /// <summary>True when both list the same files with the same content (time and metadata aside).</summary>
    public bool HasSameContentAs(Snapshot other)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (Roots.Count != other.Roots.Count)
        {
            return false;
        }

        foreach (var root in Roots)
        {
            var match = other.Roots.FirstOrDefault(r => r.Name == root.Name);
            if (match is null || match.Files.Count != root.Files.Count)
            {
                return false;
            }

            var hashes = match.Files.ToDictionary(f => f.Path, f => f.Hash, StringComparer.Ordinal);
            if (root.Files.Any(f => !hashes.TryGetValue(f.Path, out var hash) || hash != f.Hash))
            {
                return false;
            }
        }

        return true;
    }
}

/// <summary>A named root and its files, paths relative to it with '/' separators.</summary>
public sealed record SnapshotRoot(string Name, IReadOnlyList<SnapshotFile> Files);

/// <summary>A file: its BLAKE3 hash and the chunks that make it up, in order.</summary>
public sealed record SnapshotFile(
    string Path,
    long Size,
    DateTimeOffset Modified,
    ContentId Hash,
    IReadOnlyList<ContentId> Chunks);

/// <summary>A snapshot with its id.</summary>
public sealed record SnapshotEntry(ContentId Id, Snapshot Snapshot);
