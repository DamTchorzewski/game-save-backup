namespace SaveVault.Storage;

/// <summary>The paths of a vault's files (docs/storage-format.md).</summary>
internal sealed class VaultLayout(string root)
{
    public string Root { get; } = Path.GetFullPath(root);

    public string ConfigPath => Path.Combine(Root, "config");

    public string LockPath => Path.Combine(Root, "lock");

    public string PacksDirectory => Path.Combine(Root, "packs");

    public string IndexDirectory => Path.Combine(Root, "index");

    public string SnapshotsDirectory => Path.Combine(Root, "snapshots");

    public string TransactionsDirectory => Path.Combine(Root, "transactions");

    public string PackPath(ContentId id)
    {
        var hex = id.ToString();
        return Path.Combine(PacksDirectory, hex[..2], hex);
    }

    public string IndexPath(ContentId id) => Path.Combine(IndexDirectory, id.ToString());

    public string SnapshotPath(ContentId id) => Path.Combine(SnapshotsDirectory, id.ToString());

    public IEnumerable<string> Directories =>
        [PacksDirectory, IndexDirectory, SnapshotsDirectory, TransactionsDirectory];

    /// <summary>Content-addressed files in a directory: names that parse as ids. Temporary files are skipped.</summary>
    public static IEnumerable<(ContentId Id, string Path)> ListIds(string directory, bool recursive = false)
    {
        if (!Directory.Exists(directory))
        {
            yield break;
        }

        var option = recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
        foreach (var path in Directory.EnumerateFiles(directory, "*", option))
        {
            if (ContentId.TryParse(Path.GetFileName(path), out var id))
            {
                yield return (id, path);
            }
        }
    }
}
