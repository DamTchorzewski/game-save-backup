using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

using SaveVault.Application.Games;
using SaveVault.Application.Saves;
using SaveVault.Domain.Games;
using SaveVault.Domain.Guard;
using SaveVault.Storage;
using SaveVault.Storage.Snapshots;

namespace SaveVault.Infrastructure.Saves;

/// <summary>
/// Profiles (docs/profiles.md): every snapshot names its profile in its metadata; which profile the live save belongs
/// to is this machine's state, in <c>profiles/active</c> inside the vault, which sync never copies. A switch is
/// recorded in <c>profiles/switch.json</c> before the live save is touched, so a crash in the middle is finished or
/// undone the next time the vault is used.
/// </summary>
public sealed partial class VaultSaveStore
{
    private const string ProfileMeta = "profile";

    /// <summary>On the first snapshot of a profile: the profile it was started from.</summary>
    private const string ProfileFromMeta = "profile-from";

    private const string BeforeSwitchMeta = "before-switch";

    /// <summary>On the first snapshot of a profile: the id of the snapshot it was started from.</summary>
    private const string ForkOfMeta = "fork-of";

    private string ActivePath => Path.Combine(VaultPath, "profiles", "active");

    private string SwitchPath => Path.Combine(VaultPath, "profiles", "switch.json");

    private FaultInjector Faults => options?.Faults ?? FaultInjector.None;

    public Task<IReadOnlyList<GameProfile>> ProfilesAsync(string gameKey, CancellationToken cancellationToken) =>
        Task.Run<IReadOnlyList<GameProfile>>(() =>
        {
            var active = GameProfile.Default;
            var snapshots = new List<SnapshotEntry>();
            if (Vault.Exists(VaultPath))
            {
                using var vault = Vault.Open(VaultPath, options);
                RecoverSwitch(vault);
                snapshots = [.. History(vault, gameKey)];
                active = ActiveProfile(gameKey);
            }

            var profiles = snapshots.GroupBy(e => ProfileOf(e.Snapshot), StringComparer.Ordinal)
                .Select(g => new GameProfile(g.Key, g.Count(), g.Max(e => e.Snapshot.Time), g.Key == active))
                .ToList();
            if (!profiles.Any(p => p.IsActive))
            {
                profiles.Add(new GameProfile(active, 0, null, IsActive: true));
            }

            // Main first, then the others by name.
            return
            [
                .. profiles.OrderBy(p => p.Name == GameProfile.Default ? 0 : 1)
                    .ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase),
            ];
        }, cancellationToken);

    public Task<GameSnapshot> CreateProfileAsync(DetectedGame game, string name, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(game);
        return Task.Run(async () =>
        {
            var clean = GameProfile.Clean(name)
                ?? throw new VaultException($"A profile name needs 1 to {GameProfile.MaxNameLength} characters.");
            using var vault = OpenOrCreate();
            RecoverSwitch(vault);
            var key = GameKey.Of(game);
            if (History(vault, key).Any(e => string.Equals(ProfileOf(e.Snapshot), clean, StringComparison.OrdinalIgnoreCase)))
            {
                throw new VaultException($"{game.Title} already has a profile named {clean}.");
            }

            using var stage = new RegistryStage(Registry, game.RegistryKeys);
            var sources = LiveSources(game, stage);
            if (sources.Count == 0)
            {
                throw new VaultException($"No save of {game.Title} exists on disk to start the profile from.");
            }

            // The live save stays in the old profile too, so it is not lost when the new one moves on.
            var active = ActiveProfile(key);
            var kept = await Backup(vault, key, game.Title, SnapshotReason.Manual, sources, cancellationToken).ConfigureAwait(false);
            var copy = await Backup(vault, key, game.Title, SnapshotReason.Manual, sources, cancellationToken,
                new Dictionary<string, string> { [ProfileFromMeta] = active, [ForkOfMeta] = kept.Id.ToString() }, clean)
                .ConfigureAwait(false);
            SetActiveProfile(key, clean);
            return ToGameSnapshot(copy.Id, copy.Snapshot, Accepted()) with { ForkOf = kept.Id.ToString(), ForkProfile = active };
        }, cancellationToken);
    }

    public Task<GameSnapshot> ForkProfileAsync(string gameKey, string snapshotId, string name,
        CancellationToken cancellationToken) =>
        Task.Run(() =>
        {
            var clean = GameProfile.Clean(name)
                ?? throw new VaultException($"A profile name needs 1 to {GameProfile.MaxNameLength} characters.");
            using var vault = Vault.Open(VaultPath, options);
            RecoverSwitch(vault);
            var history = History(vault, gameKey).ToList();
            var id = vault.ResolveSnapshotId(snapshotId);
            var source = history.FirstOrDefault(e => e.Id == id)
                ?? throw new VaultException("That snapshot is not one of this game's.");
            if (history.Any(e => string.Equals(ProfileOf(e.Snapshot), clean, StringComparison.OrdinalIgnoreCase))
                || string.Equals(ActiveProfile(gameKey), clean, StringComparison.OrdinalIgnoreCase))
            {
                throw new VaultException($"There is already a profile named {clean}.");
            }

            var accepted = Accepted();
            if (Verdict(source.Id, source.Snapshot, accepted) == GuardVerdict.Suspicious)
            {
                throw new VaultException(
                    "The Corruption Guard flagged that snapshot. Mark it as good first if you want to start from it.");
            }

            // Same files and guard record, a new place in the tree: the fork is its own profile's first snapshot.
            var from = ProfileOf(source.Snapshot);
            var copyId = vault.CopySnapshot(source.Id, snapshot =>
            {
                var meta = new Dictionary<string, string>(snapshot.Meta, StringComparer.Ordinal)
                {
                    [ProfileMeta] = clean,
                    [ReasonMeta] = "manual",
                    [ProfileFromMeta] = from,
                    [ForkOfMeta] = source.Id.ToString(),
                };
                meta.Remove(BeforeSwitchMeta);
                return snapshot with { Time = Now(), Parent = source.Id, Tags = [], Meta = meta };
            });
            var fork = ToGameSnapshot(copyId, vault.GetSnapshot(copyId), accepted);
            return fork with { ForkOf = source.Id.ToString(), ForkProfile = from };
        }, cancellationToken);

    public Task<ProfileSwitchResult> SwitchProfileAsync(DetectedGame game, string name,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(game);
        return Task.Run(async () =>
        {
            using var vault = Vault.Open(VaultPath, options);
            RecoverSwitch(vault);
            var key = GameKey.Of(game);
            var from = ActiveProfile(key);
            var accepted = Accepted();
            var target = History(vault, key).Where(e => ProfileOf(e.Snapshot) == name)
                .LastOrDefault(e => Verdict(e.Id, e.Snapshot, accepted) != GuardVerdict.Suspicious)
                ?? throw new VaultException($"{game.Title} has no good snapshot in a profile named {name}.");

            // 1. Keep what is live in the profile it belongs to.
            GameSnapshot? kept = null;
            using var stage = new RegistryStage(Registry, game.RegistryKeys);
            var live = LiveSources(game, stage);
            if (live.Count > 0)
            {
                var backup = await Backup(vault, key, game.Title, SnapshotReason.Safety, live, cancellationToken,
                    new Dictionary<string, string> { [BeforeSwitchMeta] = name }, from).ConfigureAwait(false);
                kept = ToGameSnapshot(backup.Id, backup.Snapshot, accepted);
            }

            // 2. Say what is about to happen, then 3. swap the files in one journaled transaction (ADR 0004).
            WriteSwitch(new SwitchIntent(key, from, name, target.Id.ToString()));
            Faults.Hit("switch:intent-written");
            var targets = RestoreTargets(target.Snapshot);
            if (targets.Count > 0)
            {
                await vault.RestoreAsync(target.Id, targets, cancellationToken).ConfigureAwait(false);
            }

            ImportRegistry(vault, target.Snapshot);
            Faults.Hit("switch:restored");

            // 4. The live save is the other profile's now.
            SetActiveProfile(key, name);
            File.Delete(SwitchPath);
            return new ProfileSwitchResult(kept, ToGameSnapshot(target.Id, target.Snapshot, accepted));
        }, cancellationToken);
    }

    /// <summary>
    /// Finishes a switch that a crash interrupted. Opening the vault has already finished or undone the file swap;
    /// whichever it was, the live files say which profile they belong to.
    /// </summary>
    private void RecoverSwitch(Vault vault)
    {
        if (!File.Exists(SwitchPath))
        {
            return;
        }

        SwitchIntent? intent;
        try
        {
            intent = JsonSerializer.Deserialize(File.ReadAllBytes(SwitchPath), ProfileJson.Default.SwitchIntent);
        }
        catch (JsonException)
        {
            intent = null;
        }

        if (intent is not null && ContentId.TryParse(intent.Snapshot, out var id))
        {
            var target = vault.GetSnapshot(id);
            SetActiveProfile(intent.Game, Matches(target) ? intent.To : intent.From);
        }

        File.Delete(SwitchPath);
    }

    /// <summary>Whether every file of the snapshot is on disk with the same content.</summary>
    private bool Matches(Snapshot snapshot) =>
        snapshot.Roots.All(root =>
        {
            var location = snapshot.Meta.GetValueOrDefault(RootMeta + root.Name);
            if (location is null)
            {
                return false;
            }

            if (snapshot.Meta.GetValueOrDefault(KindMeta + root.Name) == RegistryKind)
            {
                var export = Registry.Export(new RegistryLocation(location, SaveKind.Save,
                    snapshot.Meta.GetValueOrDefault(PrefixMeta + root.Name)));
                return export is not null && root.Files.Count == 1 && ContentId.Compute(export) == root.Files[0].Hash;
            }

            var folder = snapshot.Meta.GetValueOrDefault(KindMeta + root.Name) == "file"
                ? Path.GetDirectoryName(location)!
                : location;
            return root.Files.All(f =>
            {
                var path = Path.Combine(folder, f.Path);
                return File.Exists(path) && new FileInfo(path).Length == f.Size
                                         && ContentId.Compute(File.ReadAllBytes(path)) == f.Hash;
            });
        });

    /// <summary>Where each file root of a snapshot goes back to; registry roots are imported instead.</summary>
    private static List<RestoreTarget> RestoreTargets(Snapshot snapshot) =>
    [
        .. snapshot.Roots.Where(r => snapshot.Meta.GetValueOrDefault(KindMeta + r.Name) != RegistryKind).Select(r =>
        {
            var path = snapshot.Meta[RootMeta + r.Name];
            if (snapshot.Meta.GetValueOrDefault(KindMeta + r.Name) == "file")
            {
                return new RestoreTarget(r.Name, Path.GetDirectoryName(path)!);
            }

            // Files of the other profile that this one does not have are removed (and kept in the safety snapshot).
            return new RestoreTarget(r.Name, path, Directory.Exists(path)
                ? [.. Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories)
                    .Select(f => Path.GetRelativePath(path, f).Replace('\\', '/'))]
                : null);
        }),
    ];

    /// <summary>The save files and folders of the game that exist, and its registry keys exported to the stage.</summary>
    private static List<Source> LiveSources(DetectedGame game, RegistryStage stage) =>
    [
        .. game.Locations
            .Where(l => l.IsDirectory ? Directory.Exists(l.Path) : File.Exists(l.Path))
            .Select(l => new Source(RootName(l.Path), l)),
        .. stage.Sources,
    ];

    /// <summary>The roots of a snapshot as sources: where each was backed up from, or which registry key.</summary>
    private static List<Source> RootsOf(Snapshot snapshot) =>
    [
        .. snapshot.Roots.Select(r =>
        {
            var path = snapshot.Meta[RootMeta + r.Name];
            return snapshot.Meta.GetValueOrDefault(KindMeta + r.Name) switch
            {
                RegistryKind => new Source(r.Name, new SaveLocation(path, SaveKind.Save, false),
                    new RegistryLocation(path, SaveKind.Save, snapshot.Meta.GetValueOrDefault(PrefixMeta + r.Name))),
                "file" => new Source(r.Name, new SaveLocation(path, SaveKind.Save, false)),
                _ => new Source(r.Name, new SaveLocation(path, SaveKind.Save, true)),
            };
        }),
    ];

    /// <summary>Writes the registry keys of a snapshot back; returns how many keys were written.</summary>
    private int ImportRegistry(Vault vault, Snapshot snapshot)
    {
        var count = 0;
        foreach (var source in RootsOf(snapshot))
        {
            var root = snapshot.Roots.First(r => r.Name == source.Name);
            if (source.Key is null || root.Files.Count != 1)
            {
                continue;
            }

            var export = vault.ReadFile(root.Files[0]);
            if (Registry.Export(source.Key) is { } live && ContentId.Compute(live) == root.Files[0].Hash)
            {
                continue;
            }

            Registry.Import(source.Key, export);
            count++;
        }

        return count;
    }

    private DateTimeOffset Now() => (options?.Time ?? TimeProvider.System).GetUtcNow();

    /// <summary>
    /// A game's history (oldest first) as the app shows it, each forked profile's first snapshot pointing at the
    /// snapshot it started from. Profiles made before forks were recorded point at the newest snapshot of the profile
    /// they came from that is not newer than them.
    /// </summary>
    private static List<GameSnapshot> ToHistory(IReadOnlyList<SnapshotEntry> history, HashSet<string> accepted)
    {
        var ids = history.Select(e => e.Id.ToString()).ToHashSet(StringComparer.Ordinal);
        var result = new List<GameSnapshot>(history.Count);
        foreach (var entry in history)
        {
            var game = ToGameSnapshot(entry.Id, entry.Snapshot, accepted);
            if (entry.Snapshot.Meta.GetValueOrDefault(ProfileFromMeta) is { } from && from != game.Profile)
            {
                var forkOf = entry.Snapshot.Meta.GetValueOrDefault(ForkOfMeta);
                if (forkOf is null || !ids.Contains(forkOf))
                {
                    forkOf = history.LastOrDefault(o => o.Id != entry.Id && ProfileOf(o.Snapshot) == from
                                                        && o.Snapshot.Time <= entry.Snapshot.Time)?.Id.ToString();
                }

                game = game with { ForkOf = forkOf, ForkProfile = from };
            }

            result.Add(game);
        }

        return result;
    }

    private static string ProfileOf(Snapshot snapshot) =>
        snapshot.Meta.GetValueOrDefault(ProfileMeta) ?? GameProfile.Default;

    private string ActiveProfile(string key) => ReadActive().GetValueOrDefault(key) ?? GameProfile.Default;

    private Dictionary<string, string> ReadActive()
    {
        var active = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!File.Exists(ActivePath))
        {
            return active;
        }

        foreach (var line in File.ReadAllLines(ActivePath))
        {
            var tab = line.IndexOf('\t', StringComparison.Ordinal);
            if (tab > 0)
            {
                active[line[..tab]] = line[(tab + 1)..];
            }
        }

        return active;
    }

    private void SetActiveProfile(string key, string profile)
    {
        var active = ReadActive();
        if (profile == GameProfile.Default)
        {
            active.Remove(key);
        }
        else
        {
            active[key] = profile;
        }

        WriteAtomically(ActivePath,
            Encoding.UTF8.GetBytes(string.Concat(active.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => $"{p.Key}\t{p.Value}\n"))));
    }

    private void WriteSwitch(SwitchIntent intent) =>
        WriteAtomically(SwitchPath, JsonSerializer.SerializeToUtf8Bytes(intent, ProfileJson.Default.SwitchIntent));

    private static void WriteAtomically(string path, byte[] bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            stream.Write(bytes);
            stream.Flush(flushToDisk: true);
        }

        File.Move(temp, path, overwrite: true);
    }
}

/// <summary>One root of a backup: a save file or folder, or a registry key exported to a file (<see cref="Key"/> set).</summary>
internal sealed record Source(string Name, SaveLocation Location, RegistryLocation? Key = null)
{
    public void Deconstruct(out string name, out SaveLocation location)
    {
        name = Name;
        location = Location;
    }
}

/// <summary>
/// Registry keys exported to files in a temporary folder for the length of a backup, one file per key
/// (<c>registry.reg</c>), so the chunk store backs them up like any save file. The folder is deleted on dispose.
/// </summary>
internal sealed class RegistryStage : IDisposable
{
    public const string FileName = "registry.reg";

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "savevault-registry", Guid.NewGuid().ToString("N"));

    public RegistryStage(IRegistryStore registry, IEnumerable<RegistryLocation> keys)
    {
        var sources = new List<Source>();
        foreach (var key in keys)
        {
            var export = registry.Export(key);
            if (export is null)
            {
                continue;
            }

            var name = VaultSaveStore.RegistryRootName(key);
            var file = Path.Combine(_folder, name, FileName);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file, export);
            sources.Add(new Source(name, new SaveLocation(file, key.Kind, false), key));
        }

        Sources = sources;
    }

    public IReadOnlyList<Source> Sources { get; }

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }
}

internal sealed record SwitchIntent(string Game, string From, string To, string Snapshot);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(SwitchIntent))]
internal sealed partial class ProfileJson : JsonSerializerContext;
