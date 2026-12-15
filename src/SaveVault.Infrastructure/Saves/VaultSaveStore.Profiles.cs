using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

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

            var sources = LiveSources(game);
            if (sources.Count == 0)
            {
                throw new VaultException($"No save of {game.Title} exists on disk to start the profile from.");
            }

            // The live save stays in the old profile too, so it is not lost when the new one moves on.
            var active = ActiveProfile(key);
            await Backup(vault, key, game.Title, SnapshotReason.Manual, sources, cancellationToken).ConfigureAwait(false);
            var copy = await Backup(vault, key, game.Title, SnapshotReason.Manual, sources, cancellationToken,
                new Dictionary<string, string> { ["profile-from"] = active }, clean).ConfigureAwait(false);
            SetActiveProfile(key, clean);
            return ToGameSnapshot(copy.Id, copy.Snapshot, Accepted());
        }, cancellationToken);
    }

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
            var live = LiveSources(game);
            if (live.Count > 0)
            {
                var backup = await Backup(vault, key, game.Title, SnapshotReason.Safety, live, cancellationToken,
                    new Dictionary<string, string> { ["before-switch"] = name }, from).ConfigureAwait(false);
                kept = ToGameSnapshot(backup.Id, backup.Snapshot, accepted);
            }

            // 2. Say what is about to happen, then 3. swap the files in one journaled transaction (ADR 0004).
            WriteSwitch(new SwitchIntent(key, from, name, target.Id.ToString()));
            Faults.Hit("switch:intent-written");
            await vault.RestoreAsync(target.Id, RestoreTargets(target.Snapshot), cancellationToken).ConfigureAwait(false);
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
    private static bool Matches(Snapshot snapshot) =>
        snapshot.Roots.All(root =>
        {
            var location = snapshot.Meta.GetValueOrDefault(RootMeta + root.Name);
            if (location is null)
            {
                return false;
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

    private static List<RestoreTarget> RestoreTargets(Snapshot snapshot) =>
    [
        .. snapshot.Roots.Select(r =>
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

    private static List<(string Name, SaveLocation Location)> LiveSources(DetectedGame game) =>
    [
        .. game.Locations
            .Where(l => l.IsDirectory ? Directory.Exists(l.Path) : File.Exists(l.Path))
            .Select(l => (RootName(l.Path), l)),
    ];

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

internal sealed record SwitchIntent(string Game, string From, string To, string Snapshot);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(SwitchIntent))]
internal sealed partial class ProfileJson : JsonSerializerContext;
