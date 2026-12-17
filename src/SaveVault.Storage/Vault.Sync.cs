using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

using SaveVault.Storage.Crypto;
using SaveVault.Storage.Sync;

namespace SaveVault.Storage;

/// <summary>
/// Two-way sync with an encrypted copy of the vault in the cloud (docs/cloud-sync.md). Packs, index files and
/// snapshots are named by the hash of their bytes and never change, so syncing is a union of file sets: what one side
/// lacks it gets. A file that was synced before and is now gone on one side was deleted there (by prune); the deletion
/// is carried over only where it cannot break anything.
/// </summary>
public sealed partial class Vault
{
    public const string KeysFile = "keys.json";

    private const string ConfigFile = "config";

    /// <summary>Syncs with the cloud. The vault lock is held throughout, so nothing else writes meanwhile.</summary>
    public async Task<SyncResult> SyncAsync(IRemoteStore remote, FileCipher cipher, Guid remoteId,
        SyncOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(remote);
        ArgumentNullException.ThrowIfNull(cipher);
        options ??= new SyncOptions();
        var progress = options.Progress;
        progress?.Report(new SyncProgress(SyncPhase.Listing, 0, 0, 0));

        var remoteFiles = (await remote.ListAsync(cancellationToken).ConfigureAwait(false))
            .Select(f => f.Path).Where(p => p != KeysFile).ToHashSet(StringComparer.Ordinal);
        var local = LocalSyncFiles();
        var statePath = Path.Combine(_layout.Root, "sync", (options.StateName ?? remoteId.ToString("N")) + ".json");
        var synced = LoadSyncState(statePath);

        // A cloud that lost the config it had is a broken or wrong place (an emptied folder, another remote), not a
        // prune: syncing with it would read every deletion as a prune.
        if (synced.Count > 0 && !remoteFiles.Contains(ConfigFile))
        {
            throw new VaultException(
                $"{remote.Name} no longer holds the vault synced before. Nothing was changed; check that it is the right place.");
        }

        await CheckConfigAsync(remote, cipher, remoteFiles, cancellationToken).ConfigureAwait(false);

        long up = 0, down = 0;
        int uploaded = 0, downloaded = 0, deletedRemote = 0, forgotten = 0;

        // Download what other machines added: packs before index files before snapshots, so a snapshot never arrives
        // before the data it needs.
        var toDownload = Ordered(remoteFiles.Where(p => !local.ContainsKey(p) && !synced.Contains(p) && IsContent(p)));
        var toDeleteRemote = Ordered(remoteFiles.Where(p => !local.ContainsKey(p) && synced.Contains(p) && IsContent(p)))
            .AsEnumerable().Reverse().ToList();
        for (var i = 0; i < toDownload.Count; i++)
        {
            var path = toDownload[i];
            progress?.Report(new SyncProgress(SyncPhase.Downloading, i, toDownload.Count, down));
            var sealedBytes = await remote.ReadAsync(path, cancellationToken).ConfigureAwait(false);
            if (sealedBytes is null)
            {
                continue;
            }

            var plain = cipher.Decrypt(path, sealedBytes);
            var id = ContentId.Parse(Path.GetFileName(path));
            if (ContentId.Compute(plain) != id)
            {
                throw new CorruptDataException($"{path} in {remote.Name} does not match its name; it is not used.");
            }

            AtomicFile.Write(LocalPath(path), plain, Faults, "sync");
            local[path] = LocalPath(path);
            down += sealedBytes.Length;
            downloaded++;
        }

        // Upload what this machine added; a snapshot synced before and gone from the cloud was pruned elsewhere.
        var forget = new List<ContentId>();
        var toUpload = new List<string>();
        foreach (var path in Ordered(local.Keys.Where(p => !remoteFiles.Contains(p) && IsContent(p))))
        {
            if (synced.Contains(path) && options.FollowRemoteDeletes && path.StartsWith("snapshots/", StringComparison.Ordinal))
            {
                forget.Add(ContentId.Parse(Path.GetFileName(path)));
            }
            else
            {
                toUpload.Add(path);
            }
        }

        for (var i = 0; i < toUpload.Count; i++)
        {
            var path = toUpload[i];
            progress?.Report(new SyncProgress(SyncPhase.Uploading, i, toUpload.Count, up));
            var bytes = await File.ReadAllBytesAsync(local[path], cancellationToken).ConfigureAwait(false);
            var sealedBytes = cipher.Encrypt(path, bytes);
            await remote.WriteAsync(path, sealedBytes, cancellationToken).ConfigureAwait(false);
            remoteFiles.Add(path);
            up += sealedBytes.Length;
            uploaded++;
        }

        // Deletions last, snapshots first, so the cloud never holds a snapshot whose data is gone.
        for (var i = 0; i < toDeleteRemote.Count; i++)
        {
            progress?.Report(new SyncProgress(SyncPhase.Deleting, i, toDeleteRemote.Count, 0));
            await remote.DeleteAsync(toDeleteRemote[i], cancellationToken).ConfigureAwait(false);
            remoteFiles.Remove(toDeleteRemote[i]);
            deletedRemote++;
        }

        if (forget.Count > 0)
        {
            forgotten = Forget(forget);
            foreach (var id in forget)
            {
                local.Remove("snapshots/" + id);
            }
        }

        foreach (var merged in options.MergedFiles)
        {
            if (await MergeLinesAsync(remote, cipher, merged, cancellationToken).ConfigureAwait(false))
            {
                uploaded++;
            }
        }

        SaveSyncState(statePath, local.Keys.Where(remoteFiles.Contains).Append(ConfigFile));
        if (downloaded > 0)
        {
            LoadIndex();
        }

        progress?.Report(new SyncProgress(SyncPhase.Done, 1, 1, up + down));
        var snapshots = VaultLayout.ListIds(_layout.SnapshotsDirectory).Select(e => e.Id.ToString()).ToList();
        return new SyncResult(uploaded, downloaded, deletedRemote, forgotten, up, down, snapshots.Count)
        {
            // Everything here is in the cloud now: the union went both ways.
            SnapshotIds = snapshots,
        };
    }

    private async Task CheckConfigAsync(IRemoteStore remote, FileCipher cipher, HashSet<string> remoteFiles,
        CancellationToken cancellationToken)
    {
        if (!remoteFiles.Contains(ConfigFile))
        {
            await remote.WriteAsync(ConfigFile, cipher.Encrypt(ConfigFile, File.ReadAllBytes(_layout.ConfigPath)),
                cancellationToken).ConfigureAwait(false);
            remoteFiles.Add(ConfigFile);
            return;
        }

        var bytes = await remote.ReadAsync(ConfigFile, cancellationToken).ConfigureAwait(false)
            ?? throw new VaultException($"{remote.Name} lost its config while syncing.");
        var theirs = VaultConfig.Decode(cipher.Decrypt(ConfigFile, bytes), $"{remote.Name}/{ConfigFile}");
        if (theirs.Chunker != Config.Chunker)
        {
            throw new VaultException(
                $"The vault in {remote.Name} cuts files with other chunk sizes and cannot be merged with this one.");
        }
    }

    /// <summary>A file of lines both sides add to: the union goes to both. True when the cloud got lines.</summary>
    private async Task<bool> MergeLinesAsync(IRemoteStore remote, FileCipher cipher, string path,
        CancellationToken cancellationToken)
    {
        var localPath = LocalPath(path);
        var mine = File.Exists(localPath) ? Lines(File.ReadAllBytes(localPath)) : [];
        var sealedBytes = await remote.ReadAsync(path, cancellationToken).ConfigureAwait(false);
        var theirs = sealedBytes is null ? [] : Lines(cipher.Decrypt(path, sealedBytes));
        var union = new SortedSet<string>(mine, StringComparer.Ordinal);
        union.UnionWith(theirs);
        var bytes = Encoding.UTF8.GetBytes(string.Concat(union.Select(l => l + "\n")));
        if (!union.SetEquals(mine))
        {
            AtomicFile.Write(localPath, bytes, Faults, "sync");
        }

        // Nothing to add on either side (or nothing at all yet): no upload.
        if (union.SetEquals(theirs) && (sealedBytes is not null || union.Count == 0))
        {
            return false;
        }

        await remote.WriteAsync(path, cipher.Encrypt(path, bytes), cancellationToken).ConfigureAwait(false);
        return true;
    }

    private static HashSet<string> Lines(byte[] bytes) =>
        Encoding.UTF8.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet(StringComparer.Ordinal);

    /// <summary>The vault's content files by their cloud path.</summary>
    private Dictionary<string, string> LocalSyncFiles()
    {
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (id, path) in VaultLayout.ListIds(_layout.PacksDirectory, recursive: true))
        {
            files[$"packs/{id.ToString()[..2]}/{id}"] = path;
        }

        foreach (var (id, path) in VaultLayout.ListIds(_layout.IndexDirectory))
        {
            files[$"index/{id}"] = path;
        }

        foreach (var (id, path) in VaultLayout.ListIds(_layout.SnapshotsDirectory))
        {
            files[$"snapshots/{id}"] = path;
        }

        return files;
    }

    private string LocalPath(string cloudPath) => SafePath.Resolve(_layout.Root, cloudPath);

    private static bool IsContent(string path)
    {
        var parts = path.Split('/');
        return parts switch
        {
            ["packs", var prefix, var name] => ContentId.TryParse(name, out var id) && id.ToString()[..2] == prefix,
            ["index" or "snapshots", var name] => ContentId.TryParse(name, out _),
            _ => false,
        };
    }

    private static List<string> Ordered(IEnumerable<string> paths) =>
        [.. paths.OrderBy(p => p.StartsWith("packs/", StringComparison.Ordinal) ? 0 : p.StartsWith("index/", StringComparison.Ordinal) ? 1 : 2)
            .ThenBy(p => p, StringComparer.Ordinal)];

    private static HashSet<string> LoadSyncState(string path)
    {
        if (!File.Exists(path))
        {
            return new HashSet<string>(StringComparer.Ordinal);
        }

        try
        {
            var state = JsonSerializer.Deserialize(File.ReadAllBytes(path), SyncJsonContext.Default.SyncState);
            return new HashSet<string>(state?.Files ?? [], StringComparer.Ordinal);
        }
        catch (JsonException)
        {
            // Without a state everything counts as new: files are uploaded or downloaded, nothing is deleted.
            return new HashSet<string>(StringComparer.Ordinal);
        }
    }

    private void SaveSyncState(string path, IEnumerable<string> files) =>
        AtomicFile.Write(path, JsonSerializer.SerializeToUtf8Bytes(
            new SyncState([.. files.Order(StringComparer.Ordinal)]), SyncJsonContext.Default.SyncState), Faults, "sync");
}

internal sealed record SyncState(IReadOnlyList<string> Files);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(SyncState))]
internal sealed partial class SyncJsonContext : JsonSerializerContext;
