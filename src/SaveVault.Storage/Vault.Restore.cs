using SaveVault.Storage.Format;
using SaveVault.Storage.Snapshots;
using SaveVault.Storage.Transactions;

namespace SaveVault.Storage;

public sealed partial class Vault
{
    /// <summary>
    /// Restores roots of a snapshot into folders, as one transaction: every file is first written next to its target
    /// and verified against its hash, and only then are the targets swapped. A failure before the swap changes
    /// nothing; a failure or a crash during the swap is rolled back (now, or when the vault is next opened).
    /// Files already equal to the snapshot are not touched. Take a safety snapshot before calling this.
    /// </summary>
    public async Task<RestoreResult> RestoreAsync(ContentId snapshotId, IReadOnlyList<RestoreTarget> targets,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(targets);
        var snapshot = GetSnapshot(snapshotId);
        var writes = new List<(string Target, SnapshotFile File)>();
        var deletes = new List<string>();
        var unchanged = 0;
        foreach (var target in targets)
        {
            var root = snapshot.Roots.FirstOrDefault(r => r.Name == target.Root)
                       ?? throw new VaultException($"Snapshot {snapshotId.ToShortString()} has no root '{target.Root}'.");
            var inSnapshot = new HashSet<string>(StringComparer.Ordinal);
            foreach (var file in root.Files)
            {
                var full = SafePath.Resolve(target.Directory, file.Path);
                inSnapshot.Add(file.Path);
                foreach (var chunk in file.Chunks)
                {
                    if (!_index.ContainsKey(chunk))
                    {
                        throw new CorruptDataException(
                            $"Chunk {chunk.ToShortString()} of {file.Path} is missing from the vault; nothing was restored.");
                    }
                }

                if (await IsSameFileAsync(full, file, cancellationToken).ConfigureAwait(false))
                {
                    unchanged++;
                }
                else
                {
                    writes.Add((full, file));
                }
            }

            foreach (var extra in target.ExtraneousFiles ?? [])
            {
                var relative = SafePath.Normalize(extra);
                var full = SafePath.Resolve(target.Directory, relative);
                if (!inSnapshot.Contains(relative) && File.Exists(full))
                {
                    deletes.Add(full);
                }
            }
        }

        if (writes.Count == 0 && deletes.Count == 0)
        {
            return new RestoreResult(0, unchanged, 0);
        }

        var transaction = new RestoreTransaction(_layout, Faults,
            [.. writes.Select(w => (w.Target, false)), .. deletes.Select(d => (d, true))]);
        transaction.Begin();
        try
        {
            using var reader = new BlobReader(_layout);
            for (var i = 0; i < writes.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var staged = transaction.Entries[i].Staged!;
                await StageAsync(reader, writes[i].File, staged, cancellationToken).ConfigureAwait(false);
                Faults.Hit($"restore:staged:{i}");
            }
        }
        catch (Exception ex) when (ex is not SimulatedCrashException)
        {
            transaction.Abandon();
            throw;
        }

        transaction.Commit();
        return new RestoreResult(writes.Count, unchanged, deletes.Count);
    }

    private async Task StageAsync(BlobReader reader, SnapshotFile file, string staged, CancellationToken token)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(staged)!);
        using var hasher = Blake3.Hasher.New();
        var stream = new FileStream(staged, FileMode.Create, FileAccess.Write, FileShare.None, 64 * 1024,
            FileOptions.Asynchronous);
        await using (stream.ConfigureAwait(false))
        {
            foreach (var chunk in file.Chunks)
            {
                var data = reader.Read(chunk, _index[chunk]);
                hasher.Update(data);
                await stream.WriteAsync(data, token).ConfigureAwait(false);
            }

            await stream.FlushAsync(token).ConfigureAwait(false);
            stream.Flush(flushToDisk: true);
        }

        var hash = new byte[ContentId.Size];
        hasher.Finalize(hash);
        if (ContentId.FromBytes(hash) != file.Hash || new FileInfo(staged).Length != file.Size)
        {
            throw new CorruptDataException($"{file.Path} does not match the hash in its snapshot; nothing was restored.");
        }

        File.SetLastWriteTimeUtc(staged, file.Modified.UtcDateTime);
    }

    private static async Task<bool> IsSameFileAsync(string path, SnapshotFile file, CancellationToken token)
    {
        var info = new FileInfo(path);
        if (!info.Exists || info.Length != file.Size)
        {
            return false;
        }

        return await HashFileAsync(path, token).ConfigureAwait(false) == file.Hash;
    }

    /// <summary>The BLAKE3 hash of a file, as recorded in snapshots.</summary>
    public static async Task<ContentId> HashFileAsync(string path, CancellationToken cancellationToken = default)
    {
        using var hasher = Blake3.Hasher.New();
        var buffer = new byte[64 * 1024];
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
            buffer.Length, FileOptions.SequentialScan | FileOptions.Asynchronous);
        await using (stream.ConfigureAwait(false))
        {
            int read;
            while ((read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
            {
                hasher.Update(buffer.AsSpan(0, read));
            }
        }

        var hash = new byte[ContentId.Size];
        hasher.Finalize(hash);
        return ContentId.FromBytes(hash);
    }
}
