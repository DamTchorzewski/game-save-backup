using System.Globalization;
using System.Text;

using SaveVault.Domain.Games;
using SaveVault.Storage;

namespace SaveVault.Infrastructure.Saves;

/// <summary>
/// Renaming and deleting profiles, and retention per profile (docs/profiles.md). A rename writes the profile's
/// snapshots again with the new name (same content and chunks, new ids) and forgets the old ones, so the cloud copy
/// follows at the next sync. Retention is this machine's choice, kept in <c>profiles/retention</c> in the vault, and
/// applied after every backup; forgotten snapshots free their space at the next cleanup.
/// </summary>
public sealed partial class VaultSaveStore
{
    private string RetentionPath => Path.Combine(VaultPath, "profiles", "retention");

    public Task RenameProfileAsync(string gameKey, string name, string newName, CancellationToken cancellationToken) =>
        Task.Run(() =>
        {
            var clean = GameProfile.Clean(newName)
                ?? throw new VaultException($"A profile name needs 1 to {GameProfile.MaxNameLength} characters.");
            using var vault = Vault.Open(VaultPath, options);
            RecoverSwitch(vault);
            var history = History(vault, gameKey).ToList();
            var members = history.Where(e => ProfileOf(e.Snapshot) == name).ToList();
            var active = ActiveProfile(gameKey);
            if (members.Count == 0 && active != name)
            {
                throw new VaultException($"There is no profile named {name}.");
            }

            if (clean == name)
            {
                return;
            }

            if (history.Any(e => string.Equals(ProfileOf(e.Snapshot), clean, StringComparison.OrdinalIgnoreCase)
                                 && ProfileOf(e.Snapshot) != name))
            {
                throw new VaultException($"There is already a profile named {clean}.");
            }

            var renamed = vault.Rewrite(members.Select(e => e.Id), snapshot =>
            {
                var meta = new Dictionary<string, string>(snapshot.Meta, StringComparer.Ordinal) { [ProfileMeta] = clean };
                return meta;
            });

            // Profiles forked from this one follow: their first snapshots name the new profile and the new ids.
            var forks = History(vault, gameKey).Where(e =>
                    e.Snapshot.Meta.GetValueOrDefault(ProfileFromMeta) == name
                    || (e.Snapshot.Meta.GetValueOrDefault(ForkOfMeta) is { } of && ContentId.TryParse(of, out var parsed)
                        && renamed.ContainsKey(parsed)))
                .Select(e => e.Id).ToList();
            var relinked = vault.Rewrite(forks, snapshot =>
            {
                var meta = new Dictionary<string, string>(snapshot.Meta, StringComparer.Ordinal);
                if (meta.GetValueOrDefault(ProfileFromMeta) == name)
                {
                    meta[ProfileFromMeta] = clean;
                }

                if (meta.GetValueOrDefault(ForkOfMeta) is { } of && ContentId.TryParse(of, out var old)
                    && renamed.TryGetValue(old, out var target))
                {
                    meta[ForkOfMeta] = target.ToString();
                }

                return meta;
            });

            // Marks of "good" follow their snapshots to the new ids.
            var accepted = Accepted();
            var moved = renamed.Concat(relinked).Where(p => accepted.Remove(p.Key.ToString())).ToList();
            if (moved.Count > 0)
            {
                accepted.UnionWith(moved.Select(p => p.Value.ToString()));
                WriteAtomically(AcceptedPath,
                    Encoding.UTF8.GetBytes(string.Concat(accepted.Order(StringComparer.Ordinal).Select(l => l + "\n"))));
            }

            if (active == name)
            {
                SetActiveProfile(gameKey, clean);
            }

            var retention = ReadRetention();
            if (retention.Remove((gameKey, name), out var policy))
            {
                retention[(gameKey, clean)] = policy;
                WriteRetention(retention);
            }
        }, cancellationToken);

    public Task<int> DeleteProfileAsync(string gameKey, string name, CancellationToken cancellationToken) =>
        Task.Run(() =>
        {
            using var vault = Vault.Open(VaultPath, options);
            RecoverSwitch(vault);
            if (ActiveProfile(gameKey) == name)
            {
                throw new VaultException($"{name} holds the save on disk now; switch to another profile first.");
            }

            var members = History(vault, gameKey).Where(e => ProfileOf(e.Snapshot) == name).Select(e => e.Id).ToList();
            if (members.Count == 0)
            {
                throw new VaultException($"There is no profile named {name}.");
            }

            var retention = ReadRetention();
            if (retention.Remove((gameKey, name)))
            {
                WriteRetention(retention);
            }

            return vault.Forget(members);
        }, cancellationToken);

    public Task<RetentionPolicy> RetentionAsync(string gameKey, string profile, CancellationToken cancellationToken) =>
        Task.Run(() => ReadRetention().GetValueOrDefault((gameKey, profile)) ?? RetentionPolicy.KeepAll,
            cancellationToken);

    public Task<int> SetRetentionAsync(string gameKey, string profile, RetentionPolicy policy,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(policy);
        return Task.Run(() =>
        {
            var retention = ReadRetention();
            var normalized = policy.Normalized();
            if (normalized.KeepsAll)
            {
                retention.Remove((gameKey, profile));
            }
            else
            {
                retention[(gameKey, profile)] = normalized;
            }

            WriteRetention(retention);
            if (!Vault.Exists(VaultPath))
            {
                return 0;
            }

            using var vault = Vault.Open(VaultPath, options);
            return ApplyRetention(vault, gameKey, profile);
        }, cancellationToken);
    }

    /// <summary>Forgets the snapshots of a profile its retention no longer keeps; returns how many.</summary>
    private int ApplyRetention(Vault vault, string gameKey, string profile)
    {
        var policy = ReadRetention().GetValueOrDefault((gameKey, profile));
        if (policy is null || policy.KeepsAll)
        {
            return 0;
        }

        var accepted = Accepted();
        var history = History(vault, gameKey).Where(e => ProfileOf(e.Snapshot) == profile)
            .Select(e => ToGameSnapshot(e.Id, e.Snapshot, accepted)).ToList();
        var forget = policy.ToForget(history, (options?.Time ?? TimeProvider.System).GetUtcNow());
        return forget.Count == 0 ? 0 : vault.Forget(forget.Select(ContentId.Parse));
    }

    private Dictionary<(string Game, string Profile), RetentionPolicy> ReadRetention()
    {
        var policies = new Dictionary<(string, string), RetentionPolicy>();
        if (!File.Exists(RetentionPath))
        {
            return policies;
        }

        foreach (var line in File.ReadAllLines(RetentionPath))
        {
            var parts = line.Split('\t');
            if (parts.Length == 4)
            {
                policies[(parts[0], parts[1])] = new RetentionPolicy(Number(parts[2]), Number(parts[3]));
            }
        }

        return policies;

        static int? Number(string text) =>
            int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0 ? n : null;
    }

    private void WriteRetention(Dictionary<(string Game, string Profile), RetentionPolicy> policies) =>
        WriteAtomically(RetentionPath, Encoding.UTF8.GetBytes(string.Concat(policies
            .OrderBy(p => p.Key.Game, StringComparer.Ordinal).ThenBy(p => p.Key.Profile, StringComparer.Ordinal)
            .Select(p => string.Create(CultureInfo.InvariantCulture,
                $"{p.Key.Game}\t{p.Key.Profile}\t{p.Value.KeepLast}\t{p.Value.KeepDays}\n")))));
}
