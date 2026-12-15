using System.Security.Cryptography;
using System.Text;

using SaveVault.Application.Games;
using SaveVault.Application.Saves;
using SaveVault.Domain.Games;
using SaveVault.Domain.Guard;
using SaveVault.Infrastructure.Saves.Registry;
using SaveVault.Storage;
using SaveVault.Storage.Snapshots;

using ChangeKind = SaveVault.Storage.Snapshots.ChangeKind;

namespace SaveVault.Infrastructure.Saves;

/// <summary>
/// Game histories in the chunk store. Each save location of a game is one root of the snapshot, named after a hash of
/// its path so the same location keeps its name from one backup to the next (diffs compare like with like); the path
/// itself travels in the snapshot's metadata, so a restore puts files back exactly where they came from.
/// <para>Metadata keys: <c>game</c>, <c>title</c>, <c>reason</c>, <c>root.&lt;name&gt;</c> (path),
/// <c>kind.&lt;name&gt;</c> (<c>dir</c>, <c>file</c> or <c>reg</c>), <c>regprefix.&lt;name&gt;</c> (the Wine prefix of a
/// registry key), and the Corruption Guard's <c>guard*</c> keys
/// (<see cref="GuardRecords"/>).</para>
/// <para>Every backup is checked by the guard against the game's last trusted snapshot before it is written. Snapshots
/// the user marked as good are listed in <c>guard/accepted</c> in the vault, since snapshots themselves never change.</para>
/// </summary>
public sealed partial class VaultSaveStore(string vaultPath, VaultOptions? options = null, GuardOptions? guard = null)
    : ISaveStore
{
    private const string GameKeyMeta = "game";
    private const string TitleMeta = "title";
    private const string ReasonMeta = "reason";
    private const string RootMeta = "root.";
    private const string KindMeta = "kind.";
    private const string PrefixMeta = "regprefix.";
    private const string RegistryKind = "reg";

    public string VaultPath { get; } = vaultPath;

    /// <summary>The guard's thresholds; the app changes them when the user does.</summary>
    public GuardOptions Guard { get; set; } = guard ?? GuardOptions.Default;

    /// <summary>Where registry keys are read from and written to (docs/registry-saves.md).</summary>
    public IRegistryStore Registry { get; set; } = new PlatformRegistryStore();

    private string AcceptedPath => Path.Combine(VaultPath, "guard", "accepted");

    public Task<GameBackupResult> BackupAsync(DetectedGame game, SnapshotReason reason,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(game);
        return Task.Run(async () =>
        {
            using var vault = OpenOrCreate();
            var key = GameKey.Of(game);
            RecoverSwitch(vault);
            using var stage = new RegistryStage(Registry, game.RegistryKeys);
            var sources = LiveSources(game, stage);
            if (sources.Count == 0)
            {
                throw new VaultException($"No save of {game.Title} exists on disk to back up.");
            }

            var result = await Backup(vault, key, game.Title, reason, sources, cancellationToken).ConfigureAwait(false);
            if (!result.Unchanged)
            {
                ApplyRetention(vault, key, ActiveProfile(key));
            }

            return new GameBackupResult(ToGameSnapshot(result.Id, result.Snapshot, Accepted()), result.Unchanged,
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
            var accepted = Accepted();
            return
            [
                .. History(vault, gameKey).Select(e => ToGameSnapshot(e.Id, e.Snapshot, accepted)).Reverse(),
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
            var accepted = Accepted();
            foreach (var entry in vault.ListSnapshots())
            {
                if (entry.Snapshot.Meta.TryGetValue(GameKeyMeta, out var key))
                {
                    latest[key] = ToGameSnapshot(entry.Id, entry.Snapshot, accepted);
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
            var readable = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (key, value) in XboxNames(vault, older).Concat(XboxNames(vault, newer)))
            {
                readable[key] = value;
            }

            return
            [
                .. SnapshotDiff.Compute(older, newer).Changes.Select(c => new FileDifference(
                    Display(paths, c.Root, readable.GetValueOrDefault(c.Root + "/" + c.Path) ?? c.Path),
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
            RecoverSwitch(vault);
            var id = vault.ResolveSnapshotId(snapshotId);
            var snapshot = vault.GetSnapshot(id);
            var key = GameKey.Of(game);
            if (!snapshot.Meta.TryGetValue(GameKeyMeta, out var owner) || owner != key)
            {
                throw new VaultException($"Snapshot {id.ToShortString()} is not a backup of {game.Title}.");
            }

            var roots = RootsOf(snapshot);

            // 1. Safety snapshot of whatever is there now, so the restore can be undone.
            using var stage = new RegistryStage(Registry, roots.Select(r => r.Key).OfType<RegistryLocation>());
            var live = roots.Where(r => r.Key is null && (r.Location.IsDirectory
                    ? Directory.Exists(r.Location.Path)
                    : File.Exists(r.Location.Path)))
                .Concat(stage.Sources)
                .ToList();
            GameSnapshot? safety = null;
            if (live.Count > 0)
            {
                var backup = await Backup(vault, key, game.Title, SnapshotReason.Safety, live, cancellationToken,
                    new Dictionary<string, string> { ["before-restore"] = id.ToString() }).ConfigureAwait(false);
                safety = ToGameSnapshot(backup.Id, backup.Snapshot, Accepted());
            }

            // 2. One journaled transaction for every location (ADR 0004), then the registry keys.
            var targets = RestoreTargets(snapshot);
            var restored = targets.Count == 0
                ? new RestoreResult(0, 0, 0)
                : await vault.RestoreAsync(id, targets, cancellationToken).ConfigureAwait(false);
            var keys = ImportRegistry(vault, snapshot);

            // The live save is now that snapshot's: later backups go to its profile.
            SetActiveProfile(key, ProfileOf(snapshot));
            return new GameRestoreResult(safety, restored.Written + keys, restored.Unchanged, restored.Deleted);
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

    /// <summary>
    /// The game's own names of files kept in Xbox app containers (docs/xbox-saves.md), by root and blob path:
    /// <c>user_title/GUID/BLOB</c> reads as <c>user_title/container/file</c>.
    /// </summary>
    private static IEnumerable<KeyValuePair<string, string>> XboxNames(Vault vault, Snapshot snapshot)
    {
        foreach (var root in snapshot.Roots)
        {
            var files = root.Files.ToDictionary(f => f.Path, StringComparer.Ordinal);
            if (!files.Keys.Any(p => p.EndsWith(XboxContainers.IndexName, StringComparison.Ordinal)))
            {
                continue;
            }

            foreach (var file in XboxContainers.Read(files.Keys,
                         path => files.TryGetValue(path, out var f) ? vault.ReadFile(f) : null))
            {
                var parts = file.BlobPath.Split('/');
                var prefix = parts.Length > 2 ? string.Join('/', parts[..^2]) + "/" : "";
                yield return KeyValuePair.Create(root.Name + "/" + file.BlobPath, prefix + file.ReadablePath);
            }
        }
    }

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

    /// <summary>The root name of a registry key: a short hash of the key and its prefix, the same on every backup.</summary>
    internal static string RegistryRootName(RegistryLocation key) =>
        "reg-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(
            (key.WinePrefix ?? "") + "|" + key.Key.Replace('\\', '/').ToUpperInvariant())))[..12];

    private Vault OpenOrCreate() =>
        Vault.Exists(VaultPath) ? Vault.Open(VaultPath, options) : Vault.Create(VaultPath, options);

    private async Task<BackupResult> Backup(Vault vault, string key, string title, SnapshotReason reason,
        IReadOnlyList<Source> sources, CancellationToken cancellationToken,
        IReadOnlyDictionary<string, string>? extraMeta = null, string? profile = null)
    {
        profile ??= ActiveProfile(key);
        var meta = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [GameKeyMeta] = key,
            [TitleMeta] = title,
            [ReasonMeta] = reason.ToString().ToLowerInvariant(),
            [ProfileMeta] = profile,
        };
        foreach (var source in sources)
        {
            if (source.Key is { } registryKey)
            {
                meta[RootMeta + source.Name] = registryKey.Key;
                meta[KindMeta + source.Name] = RegistryKind;
                if (registryKey.WinePrefix is { } prefix)
                {
                    meta[PrefixMeta + source.Name] = prefix;
                }

                continue;
            }

            meta[RootMeta + source.Name] = source.Location.Path;
            meta[KindMeta + source.Name] = source.Location.IsDirectory ? "dir" : "file";
        }

        foreach (var (k, v) in extraMeta ?? new Dictionary<string, string>())
        {
            meta[k] = v;
        }

        // Each profile is its own line: its own parent and its own guard baseline.
        var history = History(vault, key).Where(e => ProfileOf(e.Snapshot) == profile).ToList();
        var parent = history.LastOrDefault();

        // The guard: today's files against the last snapshot that is not suspicious.
        var (current, unreadable) = Fingerprints(sources);
        var accepted = Accepted();
        var baseline = history.AsEnumerable().Reverse()
            .FirstOrDefault(e => Verdict(e.Id, e.Snapshot, accepted) != GuardVerdict.Suspicious);
        var findings = CorruptionGuard.Evaluate(current, baseline is null ? null : Baseline(baseline.Snapshot),
            Guard, unreadable);
        meta[GuardRecords.VerdictMeta] = CorruptionGuard.VerdictOf(findings).ToString().ToLowerInvariant();
        meta[GuardRecords.FingerprintsMeta] = GuardRecords.WriteFingerprints(current);
        if (findings.Count > 0)
        {
            meta[GuardRecords.FindingsMeta] = GuardRecords.WriteFindings(findings);
        }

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

    private static IEnumerable<KeyValuePair<string, (string Path, string Kind)>> RootPaths(Snapshot snapshot) =>
        snapshot.Roots
            .Where(r => snapshot.Meta.ContainsKey(RootMeta + r.Name))
            .Select(r => KeyValuePair.Create(r.Name, (snapshot.Meta[RootMeta + r.Name],
                snapshot.Meta.GetValueOrDefault(KindMeta + r.Name) ?? "dir")));

    /// <summary>The full path of a changed file, as it is on disk; a registry key by its name.</summary>
    private static string Display(Dictionary<string, (string Path, string Kind)> roots, string root, string path) =>
        roots.TryGetValue(root, out var location)
            ? location.Kind switch
            {
                RegistryKind => location.Path + " (registry)",
                "file" => PathText.Join(PathText.Normalize(Path.GetDirectoryName(location.Path)!), path),
                _ => PathText.Join(location.Path, path),
            }
            : root + "/" + path;

    public Task<IReadOnlyList<GuardEvent>> GuardEventsAsync(CancellationToken cancellationToken) =>
        Task.Run<IReadOnlyList<GuardEvent>>(() =>
        {
            if (!Vault.Exists(VaultPath))
            {
                return [];
            }

            using var vault = Vault.Open(VaultPath, options);
            var accepted = Accepted();
            return
            [
                .. vault.ListSnapshots()
                    .Select(e => (e.Snapshot, Game: ToGameSnapshot(e.Id, e.Snapshot, accepted)))
                    .Where(e => e.Game.Guard is GuardVerdict.Suspicious or GuardVerdict.Accepted)
                    .Select(e => new GuardEvent(e.Snapshot.Meta.GetValueOrDefault(GameKeyMeta) ?? "",
                        e.Snapshot.Meta.GetValueOrDefault(TitleMeta) ?? "", e.Game))
                    .Reverse(),
            ];
        }, cancellationToken);

    public Task AcceptAsync(string snapshotId, CancellationToken cancellationToken) =>
        Task.Run(() =>
        {
            using var vault = Vault.Open(VaultPath, options);
            var id = vault.ResolveSnapshotId(snapshotId).ToString();
            var accepted = Accepted();
            if (accepted.Add(id))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(AcceptedPath)!);
                var temp = AcceptedPath + ".tmp";
                File.WriteAllLines(temp, accepted.Order(StringComparer.Ordinal));
                File.Move(temp, AcceptedPath, overwrite: true);
            }
        }, cancellationToken);

    private HashSet<string> Accepted() => File.Exists(AcceptedPath)
        ? [.. File.ReadAllLines(AcceptedPath).Where(l => l.Length > 0)]
        : [];

    private static GuardVerdict Verdict(ContentId id, Snapshot snapshot, HashSet<string> accepted)
    {
        var verdict = GuardRecords.ReadVerdict(snapshot.Meta.GetValueOrDefault(GuardRecords.VerdictMeta));
        return verdict == GuardVerdict.Suspicious && accepted.Contains(id.ToString()) ? GuardVerdict.Accepted : verdict;
    }

    /// <summary>The fingerprints of a snapshot: recorded ones, or sizes from its file list for older snapshots.</summary>
    private static List<SaveFingerprint> Baseline(Snapshot snapshot)
    {
        var recorded = GuardRecords.ReadFingerprints(snapshot.Meta.GetValueOrDefault(GuardRecords.FingerprintsMeta));
        return
        [
            .. snapshot.Roots.SelectMany(r => r.Files.Select(f => r.Name + "/" + f.Path)
                .Zip(r.Files, (key, f) => recorded.GetValueOrDefault(key) ?? new SaveFingerprint(key, f.Size, "", false))),
        ];
    }

    private static (List<SaveFingerprint> Files, List<string> Unreadable) Fingerprints(IReadOnlyList<Source> sources)
    {
        var files = new List<SaveFingerprint>();
        var unreadable = new List<string>();
        foreach (var (name, location) in sources)
        {
            IEnumerable<(string Key, string Path)> entries = location.IsDirectory
                ? Directory.EnumerateFiles(location.Path, "*", SearchOption.AllDirectories)
                    .Select(f => (name + "/" + Path.GetRelativePath(location.Path, f).Replace('\\', '/'), f))
                : [(name + "/" + Path.GetFileName(location.Path), location.Path)];
            foreach (var (key, path) in entries)
            {
                try
                {
                    files.Add(GuardRecords.Read(key, path));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    unreadable.Add(key);
                }
            }
        }

        return (files, unreadable);
    }

    private static GameSnapshot ToGameSnapshot(ContentId id, Snapshot snapshot, HashSet<string> accepted) => new(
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
        snapshot.Tags,
        Verdict(id, snapshot, accepted),
        GuardRecords.ReadFindings(snapshot.Meta.GetValueOrDefault(GuardRecords.FindingsMeta)),
        ProfileOf(snapshot));
}
