namespace SaveVault.Storage.Snapshots;

/// <summary>What changed between two snapshots, file by file.</summary>
public sealed record SnapshotDiff(IReadOnlyList<FileChange> Changes)
{
    public IEnumerable<FileChange> Added => Changes.Where(c => c.Kind == ChangeKind.Added);

    public IEnumerable<FileChange> Removed => Changes.Where(c => c.Kind == ChangeKind.Removed);

    public IEnumerable<FileChange> Modified => Changes.Where(c => c.Kind == ChangeKind.Modified);

    public long SizeDelta => Changes.Sum(c => c.NewSize - c.OldSize);

    public bool IsEmpty => Changes.Count == 0;

    /// <summary>Changes from <paramref name="older"/> to <paramref name="newer"/>, ordered by root and path.</summary>
    public static SnapshotDiff Compute(Snapshot older, Snapshot newer)
    {
        ArgumentNullException.ThrowIfNull(older);
        ArgumentNullException.ThrowIfNull(newer);
        var before = Flatten(older);
        var after = Flatten(newer);
        var changes = new List<FileChange>();
        foreach (var (key, file) in after)
        {
            if (!before.TryGetValue(key, out var old))
            {
                changes.Add(new FileChange(key.Root, key.Path, ChangeKind.Added, 0, file.Size));
            }
            else if (old.Hash != file.Hash)
            {
                changes.Add(new FileChange(key.Root, key.Path, ChangeKind.Modified, old.Size, file.Size));
            }
        }

        foreach (var (key, file) in before)
        {
            if (!after.ContainsKey(key))
            {
                changes.Add(new FileChange(key.Root, key.Path, ChangeKind.Removed, file.Size, 0));
            }
        }

        return new SnapshotDiff([.. changes.OrderBy(c => c.Root, StringComparer.Ordinal)
            .ThenBy(c => c.Path, StringComparer.Ordinal)]);
    }

    private static Dictionary<(string Root, string Path), SnapshotFile> Flatten(Snapshot snapshot) =>
        snapshot.Roots.SelectMany(r => r.Files.Select(f => (Key: (r.Name, f.Path), File: f)))
            .ToDictionary(x => x.Key, x => x.File);
}

public enum ChangeKind
{
    Added,
    Modified,
    Removed,
}

public sealed record FileChange(string Root, string Path, ChangeKind Kind, long OldSize, long NewSize);
