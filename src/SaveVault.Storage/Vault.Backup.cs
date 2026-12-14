using SaveVault.Storage.Chunking;
using SaveVault.Storage.Format;
using SaveVault.Storage.Snapshots;
using SaveVault.Storage.Transactions;

namespace SaveVault.Storage;

public sealed partial class Vault
{
    /// <summary>
    /// Reads the sources, stores the chunks the vault does not have yet and writes a snapshot. Order on disk: packs,
    /// then the index that lists them, then the snapshot, so a snapshot only ever names chunks that are durable.
    /// A file that cannot be read is listed in <see cref="Snapshot.Warnings"/> instead of failing the backup.
    /// </summary>
    public async Task<BackupResult> BackupAsync(BackupRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Sources.Count == 0)
        {
            throw new VaultException("A backup needs at least one source.");
        }

        if (request.Sources.Select(s => s.Name).Distinct(StringComparer.Ordinal).Count() != request.Sources.Count)
        {
            throw new VaultException("Source names must be unique within a backup.");
        }

        using var session = new BackupSession(this);
        var roots = new List<SnapshotRoot>();
        var warnings = new List<string>();
        foreach (var source in request.Sources)
        {
            var files = new List<SnapshotFile>();
            foreach (var relative in ListSourceFiles(source, warnings))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var full = SafePath.Resolve(source.Directory, relative);
                try
                {
                    files.Add(await session.AddFileAsync(full, relative, cancellationToken).ConfigureAwait(false));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    warnings.Add($"{source.Name}/{relative}: {ex.Message}");
                }
            }

            roots.Add(new SnapshotRoot(source.Name, files));
        }

        var snapshot = new Snapshot
        {
            Time = _options.Time.GetUtcNow(),
            Host = _options.Host,
            Parent = request.Parent,
            Tags = request.Tags,
            Meta = request.Meta,
            Roots = roots,
            Warnings = warnings,
        };

        if (request.SkipIfUnchanged && request.Parent is { } parentId && warnings.Count == 0)
        {
            var parent = GetSnapshot(parentId);
            if (parent.HasSameContentAs(snapshot))
            {
                // Identical content: nothing new can be in the session, so nothing is written.
                return new BackupResult(parentId, parent, session.Stats, Unchanged: true);
            }
        }

        session.Flush();
        Faults.Hit("backup:packs-written");
        var bytes = SnapshotSerializer.Encode(snapshot);
        var id = ContentId.Compute(bytes);
        AtomicFile.Write(_layout.SnapshotPath(id), bytes, Faults, "snapshot");
        return new BackupResult(id, snapshot, session.Stats, Unchanged: false);
    }

    private static IEnumerable<string> ListSourceFiles(BackupSource source, List<string> warnings)
    {
        if (source.Files is not null)
        {
            return source.Files.Select(SafePath.Normalize).Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal);
        }

        var root = Path.GetFullPath(source.Directory);
        if (!Directory.Exists(root))
        {
            warnings.Add($"{source.Name}: the folder {root} does not exist.");
            return [];
        }

        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.Device,
            MaxRecursionDepth = 64,
        };
        return Directory.EnumerateFiles(root, "*", options)
            .Where(path => !IsOwnTemporaryFile(path))
            .Select(path => Path.GetRelativePath(root, path).Replace(Path.DirectorySeparatorChar, '/'))
            .Order(StringComparer.Ordinal)
            .ToList();
    }

    private static bool IsOwnTemporaryFile(string path)
    {
        var name = Path.GetFileName(path);
        return name.Contains(RestoreTransaction.StagedMarker, StringComparison.Ordinal)
               || name.Contains(RestoreTransaction.BackupMarker, StringComparison.Ordinal);
    }

    /// <summary>The chunks and packs of one backup.</summary>
    private sealed class BackupSession(Vault vault) : IDisposable
    {
        private readonly Dictionary<ContentId, IReadOnlyList<BlobEntry>> _newPacks = [];
        private readonly HashSet<ContentId> _pending = [];
        private PackWriter _pack = new();
        private int _files;
        private long _bytesRead;
        private int _chunks;
        private int _newChunks;
        private long _newBytes;
        private long _deduplicated;

        public BackupStats Stats => new(_files, _bytesRead, _chunks, _newChunks, _newBytes)
        {
            DeduplicatedBytes = _deduplicated,
        };

        public async Task<SnapshotFile> AddFileAsync(string fullPath, string relative, CancellationToken token)
        {
            // FileShare.ReadWrite | Delete: a game may hold its save open; we read what is on disk.
            var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete, 64 * 1024, FileOptions.SequentialScan | FileOptions.Asynchronous);
            await using (stream.ConfigureAwait(false))
            {
                var modified = File.GetLastWriteTimeUtc(fullPath);
                using var chunker = new StreamChunker(stream, vault._chunker);
                using var fileHash = Blake3.Hasher.New();
                var chunks = new List<ContentId>();
                long size = 0;
                while (true)
                {
                    var chunk = await chunker.NextAsync(token).ConfigureAwait(false);
                    if (chunk.IsEmpty)
                    {
                        break;
                    }

                    fileHash.Update(chunk.Span);
                    size += chunk.Length;
                    chunks.Add(AddChunk(chunk.Span));
                }

                var hash = new byte[ContentId.Size];
                fileHash.Finalize(hash);
                _files++;
                _bytesRead += size;
                return new SnapshotFile(relative, size, new DateTimeOffset(modified, TimeSpan.Zero),
                    ContentId.FromBytes(hash), chunks);
            }
        }

        private ContentId AddChunk(ReadOnlySpan<byte> chunk)
        {
            var id = ContentId.Compute(chunk);
            _chunks++;
            if (vault._index.ContainsKey(id) || !_pending.Add(id))
            {
                _deduplicated += chunk.Length;
                return id;
            }

            var before = _pack.Size;
            _pack.Add(id, chunk);
            _newChunks++;
            _newBytes += _pack.Size - before;
            if (_pack.IsFull)
            {
                FlushPack();
            }

            return id;
        }

        private void FlushPack()
        {
            if (_pack.Count == 0)
            {
                return;
            }

            var (packId, entries) = _pack.Write(vault._layout, vault.Faults);
            _newPacks[packId] = entries;
            _pack.Dispose();
            _pack = new PackWriter();
        }

        public void Dispose() => _pack.Dispose();

        /// <summary>Writes the last pack and one index file for every pack of this backup.</summary>
        public void Flush()
        {
            FlushPack();
            if (_newPacks.Count == 0)
            {
                return;
            }

            vault.Faults.Hit("backup:before-index");
            vault.WriteIndex(_newPacks);
            foreach (var (pack, entries) in _newPacks)
            {
                vault.AddPack(pack, entries);
            }

            _newPacks.Clear();
            _pending.Clear();
        }
    }
}
