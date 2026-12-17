using SaveVault.Storage.Chunking;
using SaveVault.Storage.Format;
using SaveVault.Storage.Snapshots;
using SaveVault.Storage.Transactions;

namespace SaveVault.Storage;

/// <summary>
/// A deduplicated, versioned store of files (docs/storage-format.md). One instance holds the vault's lock for its
/// lifetime: open it for an operation and dispose it afterwards.
/// </summary>
public sealed partial class Vault : IDisposable
{
    private readonly VaultLayout _layout;
    private readonly VaultOptions _options;
    private readonly VaultLock _lock;
    private readonly FastCdc _chunker;
    private readonly Dictionary<ContentId, BlobLocation> _index = [];
    private readonly Dictionary<ContentId, IReadOnlyList<BlobEntry>> _packs = [];
    private readonly HashSet<ContentId> _indexFiles = [];

    private Vault(VaultLayout layout, VaultConfig config, VaultOptions options, VaultLock vaultLock)
    {
        _layout = layout;
        _options = options;
        _lock = vaultLock;
        Config = config;
        _chunker = new FastCdc(config.Chunker);
    }

    public VaultConfig Config { get; }

    public string Location => _layout.Root;

    /// <summary>How many interrupted restores were rolled back or finished when the vault was opened.</summary>
    public int RecoveredTransactions { get; private set; }

    private FaultInjector Faults => _options.Faults;

    public static bool Exists(string path) => File.Exists(new VaultLayout(path).ConfigPath);

    /// <summary>Creates an empty vault in <paramref name="path"/> (an empty or missing folder) and opens it.</summary>
    public static Vault Create(string path, VaultOptions? options = null)
    {
        options ??= new VaultOptions();
        var layout = new VaultLayout(path);
        if (Directory.Exists(layout.Root) && Directory.EnumerateFileSystemEntries(layout.Root).Any())
        {
            throw new VaultException($"{layout.Root} is not empty; a new vault needs an empty folder.");
        }

        options.Chunker.Validate();
        Directory.CreateDirectory(layout.Root);
        foreach (var directory in layout.Directories)
        {
            Directory.CreateDirectory(directory);
        }

        var config = new VaultConfig
        {
            Id = Guid.NewGuid(),
            Created = options.Time.GetUtcNow(),
            Chunker = options.Chunker,
        };

        // The config is written last: a folder without it is not a vault yet.
        AtomicFile.Write(layout.ConfigPath, config.Encode(), options.Faults, "config");
        return Open(path, options);
    }

    /// <summary>Opens a vault, recovering from an interrupted restore and removing half-written files first.</summary>
    public static Vault Open(string path, VaultOptions? options = null)
    {
        options ??= new VaultOptions();
        var layout = new VaultLayout(path);
        if (!File.Exists(layout.ConfigPath))
        {
            throw new VaultException($"{layout.Root} is not a SaveVault vault (no config file).");
        }

        var vaultLock = VaultLock.Acquire(layout.LockPath, options.LockTimeout);
        try
        {
            var config = VaultConfig.Decode(File.ReadAllBytes(layout.ConfigPath), layout.ConfigPath);
            foreach (var directory in layout.Directories)
            {
                Directory.CreateDirectory(directory);
            }

            var vault = new Vault(layout, config, options, vaultLock)
            {
                RecoveredTransactions = RestoreTransaction.Recover(layout),
            };
            foreach (var directory in layout.Directories)
            {
                AtomicFile.CleanTemporaryFiles(directory);
            }

            vault.LoadIndex();
            return vault;
        }
        catch
        {
            vaultLock.Dispose();
            throw;
        }
    }

    public void Dispose() => _lock.Dispose();

    // ---- snapshots ------------------------------------------------------------------------------------------

    /// <summary>Every snapshot, oldest first. A damaged snapshot file is skipped here and reported by Check.</summary>
    public IReadOnlyList<SnapshotEntry> ListSnapshots()
    {
        var entries = new List<SnapshotEntry>();
        foreach (var (id, _) in VaultLayout.ListIds(_layout.SnapshotsDirectory))
        {
            try
            {
                entries.Add(new SnapshotEntry(id, GetSnapshot(id)));
            }
            catch (CorruptDataException)
            {
            }
        }

        return [.. entries.OrderBy(e => e.Snapshot.Time).ThenBy(e => e.Id)];
    }

    public Snapshot GetSnapshot(ContentId id)
    {
        var path = _layout.SnapshotPath(id);
        if (!File.Exists(path))
        {
            throw new VaultException($"There is no snapshot {id.ToShortString()}.");
        }

        var bytes = File.ReadAllBytes(path);
        if (ContentId.Compute(bytes) != id)
        {
            throw new CorruptDataException($"Snapshot {id.ToShortString()} does not match its hash.");
        }

        return SnapshotSerializer.Decode(bytes, id.ToShortString());
    }

    /// <summary>Finds a snapshot by a unique prefix of its id (at least 4 hex characters).</summary>
    public ContentId ResolveSnapshotId(string prefix)
    {
        ArgumentNullException.ThrowIfNull(prefix);
        if (ContentId.TryParse(prefix, out var exact))
        {
            return exact;
        }

        if (prefix.Length < 4)
        {
            throw new VaultException("Give at least 4 characters of a snapshot id.");
        }

        var matches = VaultLayout.ListIds(_layout.SnapshotsDirectory)
            .Where(s => s.Id.ToString().StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .Select(s => s.Id)
            .Take(2)
            .ToList();
        return matches.Count switch
        {
            1 => matches[0],
            0 => throw new VaultException($"No snapshot id starts with '{prefix}'."),
            _ => throw new VaultException($"More than one snapshot id starts with '{prefix}'; give more characters."),
        };
    }

    /// <summary>
    /// Writes snapshots again with other metadata and parents, then forgets the old files: the content, the time and
    /// the chunks stay the same, only the ids change. Snapshots are rewritten oldest first, so a parent that is
    /// rewritten too is named by its new id. Used to rename a profile; sync carries it over like any forget.
    /// </summary>
    /// <returns>The new id of every snapshot that was rewritten, by old id.</returns>
    public IReadOnlyDictionary<ContentId, ContentId> Rewrite(IEnumerable<ContentId> ids,
        Func<Snapshot, IReadOnlyDictionary<string, string>> meta)
    {
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentNullException.ThrowIfNull(meta);
        var renamed = new Dictionary<ContentId, ContentId>();
        var entries = ids.Distinct().Select(id => new SnapshotEntry(id, GetSnapshot(id)))
            .OrderBy(e => e.Snapshot.Time).ThenBy(e => e.Id).ToList();
        foreach (var (id, snapshot) in entries)
        {
            var parent = snapshot.Parent is { } p && renamed.TryGetValue(p, out var moved) ? moved : snapshot.Parent;
            var rewritten = snapshot with { Meta = meta(snapshot), Parent = parent };
            var bytes = SnapshotSerializer.Encode(rewritten);
            var newId = ContentId.Compute(bytes);
            if (newId == id)
            {
                continue;
            }

            AtomicFile.Write(_layout.SnapshotPath(newId), bytes, Faults, "snapshot");
            renamed[id] = newId;
        }

        // Children outside the set keep pointing at the old ids; parents are history, not structure.
        Forget(renamed.Keys);
        return renamed;
    }

    /// <summary>
    /// Writes a new snapshot with the same files as an existing one and other metadata (a fork into a new profile).
    /// The chunks are shared, so it costs one small file. The existing snapshot stays.
    /// </summary>
    public ContentId CopySnapshot(ContentId id, Func<Snapshot, Snapshot> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        var copy = change(GetSnapshot(id));
        var bytes = SnapshotSerializer.Encode(copy);
        var newId = ContentId.Compute(bytes);
        if (newId == id)
        {
            throw new VaultException("A copy of a snapshot must differ from it.");
        }

        AtomicFile.Write(_layout.SnapshotPath(newId), bytes, Faults, "snapshot");
        return newId;
    }

    /// <summary>The bytes of one file of a snapshot, read from its chunks.</summary>
    public byte[] ReadFile(SnapshotFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        using var buffer = new MemoryStream(checked((int)file.Size));
        foreach (var chunk in file.Chunks)
        {
            buffer.Write(ReadChunk(chunk));
        }

        var bytes = buffer.ToArray();
        if (ContentId.Compute(bytes) != file.Hash)
        {
            throw new CorruptDataException($"{file.Path} does not match its hash.");
        }

        return bytes;
    }

    /// <summary>Deletes snapshot files. Their chunks stay until <see cref="PruneAsync"/>.</summary>
    public int Forget(IEnumerable<ContentId> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        var removed = 0;
        foreach (var id in ids)
        {
            var path = _layout.SnapshotPath(id);
            if (File.Exists(path))
            {
                File.Delete(path);
                removed++;
            }
        }

        return removed;
    }

    public VaultStats GetStats()
    {
        long packBytes = 0;
        foreach (var pack in _packs.Keys)
        {
            var info = new FileInfo(_layout.PackPath(pack));
            if (info.Exists)
            {
                packBytes += info.Length;
            }
        }

        var raw = _index.Values.Sum(l => (long)l.RawLength);
        return new VaultStats(VaultLayout.ListIds(_layout.SnapshotsDirectory).Count(), _packs.Count, _index.Count,
            packBytes, raw);
    }

    /// <summary>
    /// What a set of snapshots costs: the bytes they would restore (every version counted in full) against the bytes
    /// their distinct chunks take in the packs, compressed. A chunk shared with other snapshots counts once here.
    /// </summary>
    public Footprint MeasureFootprint(IEnumerable<ContentId> snapshots)
    {
        ArgumentNullException.ThrowIfNull(snapshots);
        long logical = 0;
        long stored = 0;
        var seen = new HashSet<ContentId>();
        foreach (var id in snapshots)
        {
            foreach (var file in GetSnapshot(id).Roots.SelectMany(r => r.Files))
            {
                logical += file.Size;
                foreach (var chunk in file.Chunks)
                {
                    if (seen.Add(chunk) && _index.TryGetValue(chunk, out var location))
                    {
                        stored += location.Length;
                    }
                }
            }
        }

        return new Footprint(logical, stored);
    }

    // ---- index ----------------------------------------------------------------------------------------------

    private void LoadIndex()
    {
        _index.Clear();
        _packs.Clear();
        _indexFiles.Clear();
        foreach (var (id, path) in VaultLayout.ListIds(_layout.IndexDirectory))
        {
            var bytes = File.ReadAllBytes(path);
            if (ContentId.Compute(bytes) != id)
            {
                throw new CorruptDataException(
                    $"Index file {id.ToShortString()} is damaged. Run `savevault-cli vault repair` to rebuild the index.");
            }

            foreach (var (pack, entries) in IndexFile.Decode(bytes, id.ToShortString()))
            {
                AddPack(pack, entries);
            }

            _indexFiles.Add(id);
        }
    }

    private void AddPack(ContentId pack, IReadOnlyList<BlobEntry> entries)
    {
        _packs[pack] = entries;
        foreach (var entry in entries)
        {
            _index.TryAdd(entry.Id,
                new BlobLocation(pack, entry.Offset, entry.Length, entry.RawLength, entry.Encoding));
        }
    }

    private ContentId WriteIndex(IReadOnlyDictionary<ContentId, IReadOnlyList<BlobEntry>> packs)
    {
        var bytes = IndexFile.Encode(packs);
        var id = ContentId.Compute(bytes);
        AtomicFile.Write(_layout.IndexPath(id), bytes, Faults, "index");
        _indexFiles.Add(id);
        return id;
    }

    /// <summary>Reads a chunk; for tools and tests.</summary>
    public byte[] ReadChunk(ContentId id)
    {
        if (!_index.TryGetValue(id, out var location))
        {
            throw new CorruptDataException($"Chunk {id.ToShortString()} is not in the vault.");
        }

        using var reader = new BlobReader(_layout);
        return reader.Read(id, location);
    }

    internal bool ContainsChunk(ContentId id) => _index.ContainsKey(id);
}
