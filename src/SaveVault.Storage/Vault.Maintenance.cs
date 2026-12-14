using SaveVault.Storage.Format;
using SaveVault.Storage.Snapshots;

namespace SaveVault.Storage;

public sealed partial class Vault
{
    /// <summary>
    /// Removes chunks no snapshot uses. Packs with no used chunk are deleted; packs with more than
    /// <see cref="PruneOptions.RepackThreshold"/> unused bytes are rewritten with only their used chunks. Order on
    /// disk: new packs, a new index of everything that stays, then the old index files, then the old packs, so the
    /// vault is complete after a crash at any point.
    /// </summary>
    public Task<PruneResult> PruneAsync(PruneOptions? options = null, CancellationToken cancellationToken = default)
    {
        options ??= new PruneOptions();
        var used = new HashSet<ContentId>();
        foreach (var (id, _) in VaultLayout.ListIds(_layout.SnapshotsDirectory))
        {
            // A snapshot that cannot be read stops the prune: its chunks would otherwise look unused.
            foreach (var root in GetSnapshot(id).Roots)
            {
                foreach (var file in root.Files)
                {
                    used.UnionWith(file.Chunks);
                }
            }
        }

        var keep = new Dictionary<ContentId, IReadOnlyList<BlobEntry>>();
        var delete = new List<ContentId>();
        var rewrite = new List<ContentId>();
        foreach (var (pack, entries) in _packs)
        {
            cancellationToken.ThrowIfCancellationRequested();
            // A chunk counts as used in one pack only: the one the index serves it from.
            var live = entries.Where(e => used.Contains(e.Id) && _index[e.Id].Pack == pack).ToList();
            var total = entries.Sum(e => (long)e.Length);
            var dead = total - live.Sum(e => (long)e.Length);
            if (live.Count == 0)
            {
                delete.Add(pack);
            }
            else if (total > 0 && (double)dead / total > options.RepackThreshold)
            {
                rewrite.Add(pack);
            }
            else
            {
                keep[pack] = entries;
            }
        }

        var orphans = VaultLayout.ListIds(_layout.PacksDirectory, recursive: true)
            .Where(p => !_packs.ContainsKey(p.Id))
            .ToList();
        if (delete.Count == 0 && rewrite.Count == 0 && orphans.Count == 0)
        {
            return Task.FromResult(new PruneResult(0, 0, 0, 0));
        }

        long freed = 0;
        using (var reader = new BlobReader(_layout))
        {
            var writer = new PackWriter();
            foreach (var pack in rewrite)
            {
                foreach (var entry in _packs[pack].Where(e => used.Contains(e.Id) && _index[e.Id].Pack == pack))
                {
                    var location = _index[entry.Id];
                    var blob = reader.ReadEncoded(location);
                    // Verify before copying: a damaged chunk must not survive a prune as if it were good.
                    if (ContentId.Compute(BlobReader.Decode(blob, location.RawLength, location.Encoding)) != entry.Id)
                    {
                        throw new CorruptDataException(
                            $"Chunk {entry.Id.ToShortString()} is damaged; the prune stopped before deleting anything.");
                    }

                    writer.AddEncoded(entry.Id, blob, entry.RawLength, entry.Encoding);
                    if (writer.IsFull)
                    {
                        var (id, entries) = writer.Write(_layout, Faults);
                        keep[id] = entries;
                        writer.Dispose();
                        writer = new PackWriter();
                    }
                }
            }

            if (writer.Count > 0)
            {
                var (id, entries) = writer.Write(_layout, Faults);
                keep[id] = entries;
            }

            writer.Dispose();
        }

        Faults.Hit("prune:packs-rewritten");
        var oldIndexFiles = _indexFiles.ToList();
        var newIndex = WriteIndex(keep);
        Faults.Hit("prune:index-written");
        foreach (var old in oldIndexFiles.Where(i => i != newIndex))
        {
            File.Delete(_layout.IndexPath(old));
            _indexFiles.Remove(old);
        }

        Faults.Hit("prune:old-index-deleted");

        // Packs are named after their content, so a rewritten pack can have the same name as a pack that is about to be
        // deleted (an orphan left by an interrupted prune, or the same pack indexed twice). Never delete a kept pack.
        foreach (var pack in delete.Concat(rewrite).Where(p => !keep.ContainsKey(p)))
        {
            freed += DeleteFile(_layout.PackPath(pack));
        }

        foreach (var (pack, path) in orphans.Where(o => !keep.ContainsKey(o.Id)))
        {
            freed += DeleteFile(path);
        }

        _index.Clear();
        _packs.Clear();
        foreach (var (pack, entries) in keep)
        {
            AddPack(pack, entries);
        }

        return Task.FromResult(new PruneResult(delete.Count, rewrite.Count, orphans.Count, freed));
    }

    /// <summary>
    /// Checks that every snapshot reads and that every chunk it names is indexed in an existing pack. With
    /// <paramref name="readData"/>, also reads every pack and verifies every chunk against its hash.
    /// </summary>
    public Task<CheckReport> CheckAsync(bool readData = false, CancellationToken cancellationToken = default)
    {
        var errors = new List<string>();
        var warnings = new List<string>();
        var snapshots = 0;
        foreach (var (id, _) in VaultLayout.ListIds(_layout.SnapshotsDirectory))
        {
            cancellationToken.ThrowIfCancellationRequested();
            Snapshot snapshot;
            try
            {
                snapshot = GetSnapshot(id);
                snapshots++;
            }
            catch (VaultException ex)
            {
                errors.Add($"snapshot {id.ToShortString()}: {ex.Message}");
                continue;
            }

            var missing = snapshot.Roots.SelectMany(r => r.Files).SelectMany(f => f.Chunks)
                .Distinct().Count(c => !_index.ContainsKey(c));
            if (missing > 0)
            {
                errors.Add($"snapshot {id.ToShortString()}: {missing} chunk(s) are not in the index.");
            }
        }

        var onDisk = VaultLayout.ListIds(_layout.PacksDirectory, recursive: true).ToDictionary(p => p.Id, p => p.Path);
        foreach (var pack in _packs.Keys.Where(p => !onDisk.ContainsKey(p)))
        {
            errors.Add($"pack {pack.ToShortString()} is in the index but missing on disk.");
        }

        var orphans = onDisk.Keys.Count(p => !_packs.ContainsKey(p));
        if (orphans > 0)
        {
            warnings.Add($"{orphans} pack(s) are not in the index (left by an interrupted backup); prune removes them.");
        }

        if (readData)
        {
            using var reader = new BlobReader(_layout);
            foreach (var (pack, entries) in _packs.Where(p => onDisk.ContainsKey(p.Key)))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var bytes = File.ReadAllBytes(onDisk[pack]);
                if (ContentId.Compute(bytes) != pack)
                {
                    errors.Add($"pack {pack.ToShortString()} does not match its hash.");
                    continue;
                }

                foreach (var entry in entries)
                {
                    try
                    {
                        reader.Read(entry.Id, new BlobLocation(pack, entry.Offset, entry.Length, entry.RawLength,
                            entry.Encoding));
                    }
                    catch (CorruptDataException ex)
                    {
                        errors.Add(ex.Message);
                    }
                }
            }
        }

        return Task.FromResult(new CheckReport(snapshots, _packs.Count, _index.Count, errors, warnings));
    }

    /// <summary>
    /// Rebuilds the index from the trailers of the packs on disk (every pack describes itself), replacing every index
    /// file. Damaged packs are left out and reported.
    /// </summary>
    public IReadOnlyList<string> RepairIndex()
    {
        var problems = new List<string>();
        var packs = new Dictionary<ContentId, IReadOnlyList<BlobEntry>>();
        foreach (var (id, path) in VaultLayout.ListIds(_layout.PacksDirectory, recursive: true))
        {
            try
            {
                var bytes = File.ReadAllBytes(path);
                if (ContentId.Compute(bytes) != id)
                {
                    problems.Add($"pack {id.ToShortString()} does not match its hash; left out of the index.");
                    continue;
                }

                using var stream = new MemoryStream(bytes, writable: false);
                packs[id] = PackFile.ReadTrailer(stream, id.ToShortString());
            }
            catch (CorruptDataException ex)
            {
                problems.Add(ex.Message);
            }
        }

        var old = VaultLayout.ListIds(_layout.IndexDirectory).Select(i => i.Id).ToList();
        _indexFiles.Clear();
        var fresh = WriteIndex(packs);
        foreach (var id in old.Where(i => i != fresh))
        {
            File.Delete(_layout.IndexPath(id));
        }

        _index.Clear();
        _packs.Clear();
        foreach (var (pack, entries) in packs)
        {
            AddPack(pack, entries);
        }

        return problems;
    }

    private static long DeleteFile(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists)
        {
            return 0;
        }

        var length = info.Length;
        info.Delete();
        return length;
    }
}
