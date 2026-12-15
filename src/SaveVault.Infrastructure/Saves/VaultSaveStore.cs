using System.Security.Cryptography;
using System.Text;

using SaveVault.Application.Games;
using SaveVault.Application.Saves;
using SaveVault.Domain.Games;
using SaveVault.Storage;
using SaveVault.Storage.Snapshots;

using ChangeKind = SaveVault.Storage.Snapshots.ChangeKind;

namespace SaveVault.Infrastructure.Saves;

/// <summary>
/// Game histories in the chunk store. Each save location of a game is one root of the snapshot, named after a hash of
/// its path so the same location keeps its name from one backup to the next (diffs compare like with like); the path
/// itself travels in the snapshot's metadata, so a restore puts files back exactly where they came from.
/// <para>Metadata keys: <c>game</c>, <c>title</c>, <c>reason</c>, <c>root.&lt;name&gt;</c> (path),
/// <c>kind.&lt;name&gt;</c> (<c>dir</c> or <c>file</c>).</para>
/// </summary>
public sealed class VaultSaveStore(string vaultPath, VaultOptions? options = null) : ISaveStore
{
    private const string GameKeyMeta = "game";
    private const string TitleMeta = "title";
    private const string ReasonMeta = "reason";
    private const string RootMeta = "root.";
    private const string KindMeta = "kind.";

    public string VaultPath { get; } = vaultPath;

    public Task<GameBackupResult> BackupAsync(DetectedGame game, SnapshotReason reason,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(game);
        return Task.Run(async () =>
        {
            using var vault = OpenOrCreate();
            var key = GameKey.Of(game);
            var sources = game.Locations
                .Where(l => l.IsDirectory ? Directory.Exists(l.Path) : File.Exists(l.Path))
                .Select(l => (Name: RootName(l.Path), Location: l))
                .ToList();
            if (sources.Count == 0)
            {
                throw new VaultException($"No save of {game.Title} exists on disk to back up.");
            }

            var result = await Backup(vault, key, game.Title, reason, sources, cancellationToken).ConfigureAwait(false);
            return new GameBackupResult(ToGameSnapshot(result.Id, result.Snapshot), result.Unchanged,
                result.Stats.NewBytesStored);
        }, cancellationToken);
    }

    public Task<IReadOnlyList<GameSnapshot>> ListAsync(string gameKey, CancellationToken cancellationToken) =>
        Task.Run<IReadOnlyList<GameSnapshot>>(() =>
        {
            if (!Vault.Exists(VaultPath))
            {
                return [];
            }

            using var vault = Vault.Open(VaultPath, options);
            return
            [
                .. History(vault, gameKey).Select(e => ToGameSnapshot(e.Id, e.Snapshot)).Reverse(),
            ];
        }, cancellationToken);

    public Task<IReadOnlyDictionary<string, GameSnapshot>> LatestAsync(CancellationToken cancellationToken) =>
        Task.Run<IReadOnlyDictionary<string, GameSnapshot>>(() =>
        {
            var latest = new Dictionary<string, GameSnapshot>(StringComparer.Ordinal);
            if (!Vault.Exists(VaultPath))
            {
                return latest;
            }

            using var vault = Vault.Open(VaultPath, options);
            foreach (var entry in vault.ListSnapshots())
            {
                if (entry.Snapshot.Meta.TryGetValue(GameKeyMeta, out var key))
                {
                    latest[key] = ToGameSnapshot(entry.Id, entry.Snapshot);
                }
            }

            return latest;
        }, cancellationToken);

    public Task<IReadOnlyList<FileDifference>> DiffAsync(string? olderId, string newerId,
        CancellationToken cancellationToken) =>
        Task.Run<IReadOnlyList<FileDifference>>(() =>
        {
            using var vault = Vault.Open(VaultPath, options);
            var newer = vault.GetSnapshot(vault.ResolveSnapshotId(newerId));
            var older = olderId is null
                ? newer with { Roots = [] }
                : vault.GetSnapshot(vault.ResolveSnapshotId(olderId));
            var paths = RootPaths(older).Concat(RootPaths(newer))
                .GroupBy(p => p.Key).ToDictionary(g => g.Key, g => g.First().Value, StringComparer.Ordinal);
            return
            [
                .. SnapshotDiff.Compute(older, newer).Changes.Select(c => new FileDifference(
                    Display(paths, c.Root, c.Path),
                    c.Kind switch
                    {
                        ChangeKind.Added => ChangeType.Added,
                        ChangeKind.Removed => ChangeType.Removed,
                        _ => ChangeType.Modified,
                    },
                    c.OldSize, c.NewSize)),
            ];
        }, cancellationToken);

    public Task<GameRestoreResult> RestoreAsync(DetectedGame game, string snapshotId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(game);
        return Task.Run(async () =>
        {
            using var vault = Vault.Open(VaultPath, options);
            var id = vault.ResolveSnapshotId(snapshotId);
            var snapshot = vault.GetSnapshot(id);
            var key = GameKey.Of(game);
            if (!snapshot.Meta.TryGetValue(GameKeyMeta, out var owner) || owner != key)
            {
                throw new VaultException($"Snapshot {id.ToShortString()} is not a backup of {game.Title}.");
            }

            var roots = snapshot.Roots.Select(r => (
                    r.Name,
                    Location: new SaveLocation(snapshot.Meta[RootMeta + r.Name], SaveKind.Save,
                        snapshot.Meta.GetValueOrDefault(KindMeta + r.Name) != "file")))
                .ToList();

            // 1. Safety snapshot of whatever is there now, so the restore can be undone.
            var live = roots.Where(r => r.Location.IsDirectory
                    ? Directory.Exists(r.Location.Path)
                    : File.Exists(r.Location.Path))
                .ToList();
            GameSnapshot? safety = null;
            if (live.Count > 0)
            {
                var backup = await Backup(vault, key, game.Title, SnapshotReason.Safety, live, cancellationToken,
                    new Dictionary<string, string> { ["before-restore"] = id.ToString() }).ConfigureAwait(false);
                safety = ToGameSnapshot(backup.Id, backup.Snapshot);
            }

            // 2. One journaled transaction for every location (ADR 0004).
            var targets = roots.Select(r => r.Location.IsDirectory
                    ? new RestoreTarget(r.Name, r.Location.Path, Directory.Exists(r.Location.Path)
                        ? [.. Directory.EnumerateFiles(r.Location.Path, "*", SearchOption.AllDirectories)
                            .Select(f => Path.GetRelativePath(r.Location.Path, f).Replace('\\', '/'))]
                        : null)
                    : new RestoreTarget(r.Name, Path.GetDirectoryName(r.Location.Path)!))
                .ToList();
            var restored = await vault.RestoreAsync(id, targets, cancellationToken).ConfigureAwait(false);
            return new GameRestoreResult(safety, restored.Written, restored.Unchanged, restored.Deleted);
        }, cancellationToken);
    }

    public Task<StorageFootprint> FootprintAsync(string gameKey, CancellationToken cancellationToken) =>
        Task.Run(() =>
        {
            if (!Vault.Exists(VaultPath))
            {
                return StorageFootprint.Empty;
            }

            using var vault = Vault.Open(VaultPath, options);
            var footprint = vault.MeasureFootprint(History(vault, gameKey).Select(e => e.Id));
            return new StorageFootprint(footprint.Logical, footprint.Stored);
        }, cancellationToken);

    public Task<VaultSummary> SummaryAsync(CancellationToken cancellationToken) =>
        Task.Run(() =>
        {
            if (!Vault.Exists(VaultPath))
            {
                return new VaultSummary(VaultPath, false, 0, 0, StorageFootprint.Empty, 0);
            }

            using var vault = Vault.Open(VaultPath, options);
            var snapshots = vault.ListSnapshots();
            var footprint = vault.MeasureFootprint(snapshots.Select(e => e.Id));
            var stats = vault.GetStats();
            var games = snapshots.Select(e => e.Snapshot.Meta.GetValueOrDefault(GameKeyMeta)).OfType<string>()
                .Distinct(StringComparer.Ordinal).Count();
            return new VaultSummary(vault.Location, true, snapshots.Count, games,
                new StorageFootprint(footprint.Logical, footprint.Stored), stats.PackBytes);
        }, cancellationToken);

    public Task<IntegrityReport> CheckAsync(bool readData, CancellationToken cancellationToken) =>
        Task.Run(async () =>
        {
            using var vault = Vault.Open(VaultPath, options);
            var report = await vault.CheckAsync(readData, cancellationToken).ConfigureAwait(false);
            return new IntegrityReport(report.IsHealthy, report.Snapshots, report.Chunks, report.Errors,
                report.Warnings);
        }, cancellationToken);

    public Task<CleanupResult> CleanupAsync(CancellationToken cancellationToken) =>
        Task.Run(async () =>
        {
            using var vault = Vault.Open(VaultPath, options);
            var result = await vault.PruneAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            return new CleanupResult(result.PacksDeleted + result.OrphanPacksDeleted, result.PacksRewritten,
                result.BytesFreed);
        }, cancellationToken);

    /// <summary>The root name of a location: a short hash of its path, the same on every backup.</summary>
    internal static string RootName(string path)
    {
        var normalized = PathText.Normalize(path);
        if (OperatingSystem.IsWindows())
        {
            normalized = normalized.ToUpperInvariant();
        }

        return "loc-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)))[..12];
    }

    private Vault OpenOrCreate() =>
        Vault.Exists(VaultPath) ? Vault.Open(VaultPath, options) : Vault.Create(VaultPath, options);

    private static async Task<BackupResult> Backup(Vault vault, string key, string title, SnapshotReason reason,
        IReadOnlyList<(string Name, SaveLocation Location)> sources, CancellationToken cancellationToken,
        IReadOnlyDictionary<string, string>? extraMeta = null)
    {
        var meta = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [GameKeyMeta] = key,
            [TitleMeta] = title,
            [ReasonMeta] = reason.ToString().ToLowerInvariant(),
        };
        foreach (var (name, location) in sources)
        {
            meta[RootMeta + name] = location.Path;
            meta[KindMeta + name] = location.IsDirectory ? "dir" : "file";
        }

        foreach (var (k, v) in extraMeta ?? new Dictionary<string, string>())
        {
            meta[k] = v;
        }

        var parent = History(vault, key).LastOrDefault();
        return await vault.BackupAsync(new BackupRequest(
        [
            .. sources.Select(s => s.Location.IsDirectory
                ? new BackupSource(s.Name, s.Location.Path)
                : new BackupSource(s.Name, Path.GetDirectoryName(s.Location.Path)!, [Path.GetFileName(s.Location.Path)])),
        ])
        {
            Parent = parent?.Id,
            Tags = reason == SnapshotReason.Manual ? [] : [reason.ToString().ToLowerInvariant()],
            Meta = meta,
            // A manual or automatic backup of unchanged files adds nothing; a safety snapshot only needs to exist.
            SkipIfUnchanged = parent is not null,
        }, cancellationToken).ConfigureAwait(false);
    }

    private static IEnumerable<SnapshotEntry> History(Vault vault, string key) =>
        vault.ListSnapshots().Where(e => e.Snapshot.Meta.GetValueOrDefault(GameKeyMeta) == key);

    private static IEnumerable<KeyValuePair<string, (string Path, bool IsFile)>> RootPaths(Snapshot snapshot) =>
        snapshot.Roots
            .Where(r => snapshot.Meta.ContainsKey(RootMeta + r.Name))
            .Select(r => KeyValuePair.Create(r.Name, (snapshot.Meta[RootMeta + r.Name],
                snapshot.Meta.GetValueOrDefault(KindMeta + r.Name) == "file")));

    /// <summary>The full path of a changed file, as it is on disk.</summary>
    private static string Display(Dictionary<string, (string Path, bool IsFile)> roots, string root, string path) =>
        roots.TryGetValue(root, out var location)
            ? location.IsFile ? PathText.Join(PathText.Normalize(Path.GetDirectoryName(location.Path)!), path)
            : PathText.Join(location.Path, path)
            : root + "/" + path;

    private static GameSnapshot ToGameSnapshot(ContentId id, Snapshot snapshot) => new(
        id.ToString(),
        snapshot.Time,
        snapshot.FileCount,
        snapshot.TotalSize,
        snapshot.Meta.GetValueOrDefault(ReasonMeta) switch
        {
            "safety" => SnapshotReason.Safety,
            "automatic" => SnapshotReason.Automatic,
            _ => SnapshotReason.Manual,
        },
        snapshot.Tags);
}
