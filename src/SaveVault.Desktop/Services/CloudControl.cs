using Microsoft.Extensions.Logging;

using SaveVault.Application.Saves;
using SaveVault.Domain.Games;
using SaveVault.Infrastructure.Cloud;
using SaveVault.Infrastructure.Settings;
using SaveVault.Storage.Sync;

namespace SaveVault.Desktop.Services;

/// <summary>
/// The cloud copy as the app sees it: the places it goes to, how the last sync with each went, and the steps of setting
/// it up. Every place holds the same encrypted cloud vault.
/// </summary>
public interface ICloud
{
    /// <summary>Every place, the first one (which created the cloud vault) first; empty: no cloud sync.</summary>
    IReadOnlyList<CloudTarget> Targets { get; }

    /// <summary>The first place; null: no cloud sync.</summary>
    CloudTarget? Target => Targets.Count > 0 ? Targets[0] : null;

    CloudStatus? StatusOf(CloudTarget target);

    bool IsUnlocked { get; }

    bool IsSyncing { get; }

    /// <summary>A sync started or ended, here or in the watcher, or a place was added or removed.</summary>
    event Action? Changed;

    Task<IReadOnlyList<string>> ListRemotesAsync(CancellationToken cancellationToken);

    Task<bool> HasVaultAsync(CloudKind kind, string location, CancellationToken cancellationToken);

    /// <summary>Creates the cloud vault and saves it in the settings; returns the recovery key.</summary>
    Task<string> CreateAsync(CloudKind kind, string location, string passphrase, CancellationToken cancellationToken);

    /// <summary>Unlocks an existing cloud vault and saves it in the settings.</summary>
    Task ConnectAsync(CloudKind kind, string location, string secret, CancellationToken cancellationToken);

    /// <summary>Adds another place for the same cloud vault and saves it in the settings.</summary>
    Task<CloudTarget> AddAsync(CloudKind kind, string location, CancellationToken cancellationToken);

    /// <summary>Stops syncing with one place; the last place turns cloud sync off. The files there stay.</summary>
    void Remove(CloudTarget target);

    /// <summary>Syncs with every place in turn; a failure with one does not stop the others.</summary>
    /// <exception cref="Storage.VaultException">A place failed (after all were tried); its status has the error.</exception>
    Task<SyncResult> SyncAsync(IProgress<SyncProgress>? progress, CancellationToken cancellationToken);

    /// <summary>Syncs with one place.</summary>
    Task<SyncResult> SyncAsync(CloudTarget target, IProgress<SyncProgress>? progress, CancellationToken cancellationToken);

    /// <summary>Syncs soon, in the background, when the user wants syncs after backups.</summary>
    void RequestSync();

    void Disconnect();
}

public sealed partial class CloudControl(CloudService service, SettingsFile settings, Func<string> vaultPath,
    ILogger<CloudControl> logger) : ICloud, IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private int _requested;

    public event Action? Changed;

    public IReadOnlyList<CloudTarget> Targets => settings.Load().Clouds;

    public CloudTarget? Target => Targets.Count > 0 ? Targets[0] : null;

    public CloudStatus? StatusOf(CloudTarget target) => service.StatusOf(target);

    public bool IsUnlocked => Targets is [var first, ..] && service.IsUnlocked(first);

    public bool IsSyncing => _gate.CurrentCount == 0;

    public Task<IReadOnlyList<string>> ListRemotesAsync(CancellationToken cancellationToken) =>
        service.ListRemotesAsync(cancellationToken);

    public async Task<bool> HasVaultAsync(CloudKind kind, string location, CancellationToken cancellationToken) =>
        await service.FindAsync(kind, location, cancellationToken).ConfigureAwait(false) is not null;

    public async Task<string> CreateAsync(CloudKind kind, string location, string passphrase,
        CancellationToken cancellationToken)
    {
        var (target, recovery) = await service.CreateAsync(kind, location, passphrase, cancellationToken).ConfigureAwait(false);
        settings.Save(settings.Load() with { Clouds = [target] });
        Changed?.Invoke();
        return recovery;
    }

    public async Task ConnectAsync(CloudKind kind, string location, string secret, CancellationToken cancellationToken)
    {
        var target = await service.ConnectAsync(kind, location, secret, cancellationToken).ConfigureAwait(false);
        var current = settings.Load();
        // Unlocking again keeps the other places; a new cloud vault starts a new list.
        var others = current.Clouds.Where(c => c.VaultId == target.VaultId && c.Key != target.Key).ToList();
        settings.Save(current with { Clouds = [target, .. others] });
        Changed?.Invoke();
    }

    public async Task<CloudTarget> AddAsync(CloudKind kind, string location, CancellationToken cancellationToken)
    {
        var current = settings.Load();
        var first = current.Cloud ?? throw new InvalidOperationException("No cloud is set up.");
        if (current.Clouds.Any(c => c.Kind == kind && string.Equals(c.Location, location, StringComparison.Ordinal)))
        {
            throw new Storage.VaultException($"{location} is already one of the places.");
        }

        var target = await service.AddDestinationAsync(first, kind, location, cancellationToken).ConfigureAwait(false);
        settings.Save(settings.Load() with { Clouds = [.. settings.Load().Clouds, target] });
        Changed?.Invoke();
        return target;
    }

    public void Remove(CloudTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var rest = Targets.Where(c => c.Key != target.Key).ToList();
        if (rest.Count == 0)
        {
            Disconnect();
            return;
        }

        service.Forget(target);
        settings.Save(settings.Load() with { Clouds = rest });
        Changed?.Invoke();
    }

    public async Task<SyncResult> SyncAsync(IProgress<SyncProgress>? progress, CancellationToken cancellationToken)
    {
        var targets = Targets;
        if (targets.Count == 0)
        {
            throw new InvalidOperationException("No cloud is set up.");
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        Changed?.Invoke();
        try
        {
            SyncResult? total = null;
            var errors = new List<string>();
            foreach (var target in targets)
            {
                try
                {
                    var result = await service.SyncAsync(vaultPath(), target, progress, cancellationToken).ConfigureAwait(false);
                    total = total is null ? result : Add(total, result);
                }
                catch (Exception ex) when (ex is Storage.VaultException or IOException or HttpRequestException
                                               or InvalidDataException or UnauthorizedAccessException)
                {
                    errors.Add($"{target.Location}: {ex.Message}");
                }
            }

            return errors.Count == 0
                ? total!
                : throw new Storage.VaultException(string.Join(" ", errors));
        }
        finally
        {
            _gate.Release();
            Changed?.Invoke();
        }
    }

    public async Task<SyncResult> SyncAsync(CloudTarget target, IProgress<SyncProgress>? progress,
        CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        Changed?.Invoke();
        try
        {
            return await service.SyncAsync(vaultPath(), target, progress, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
            Changed?.Invoke();
        }
    }

    private static SyncResult Add(SyncResult a, SyncResult b) => new(a.Uploaded + b.Uploaded,
        a.Downloaded + b.Downloaded, a.DeletedRemote + b.DeletedRemote, a.ForgottenLocal + b.ForgottenLocal,
        a.BytesUp + b.BytesUp, a.BytesDown + b.BytesDown, b.Snapshots)
    {
        SnapshotIds = b.SnapshotIds,
    };

    public void RequestSync()
    {
        if (Targets.Count == 0 || !IsUnlocked || !settings.Load().SyncAfterBackup
            || Interlocked.Exchange(ref _requested, 1) == 1)
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            // Several backups in a row (Back up all) make one sync.
            await Task.Delay(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
            Interlocked.Exchange(ref _requested, 0);
            try
            {
                await SyncAsync(null, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // cloud.json has the error; the settings card, the sync matrix and the game page show it.
                LogBackgroundSyncFailed(logger, ex);
            }
        });
    }

    public void Disconnect()
    {
        service.Disconnect();
        settings.Save(settings.Load() with { Clouds = [] });
        Changed?.Invoke();
    }

    public void Dispose() => _gate.Dispose();

    [LoggerMessage(Level = LogLevel.Warning, Message = "Background sync failed")]
    private static partial void LogBackgroundSyncFailed(ILogger logger, Exception exception);
}

/// <summary>The store, asking the cloud for a sync after anything that changed the vault.</summary>
public sealed class SyncingSaveStore(ISaveStore inner, Action changed) : ISaveStore
{
    public async Task<GameBackupResult> BackupAsync(DetectedGame game, SnapshotReason reason,
        CancellationToken cancellationToken)
    {
        var result = await inner.BackupAsync(game, reason, cancellationToken).ConfigureAwait(false);
        if (!result.Unchanged)
        {
            changed();
        }

        return result;
    }

    public async Task<GameRestoreResult> RestoreAsync(DetectedGame game, string snapshotId,
        CancellationToken cancellationToken)
    {
        var result = await inner.RestoreAsync(game, snapshotId, cancellationToken).ConfigureAwait(false);
        changed();
        return result;
    }

    public async Task<CleanupResult> CleanupAsync(CancellationToken cancellationToken)
    {
        var result = await inner.CleanupAsync(cancellationToken).ConfigureAwait(false);
        changed();
        return result;
    }

    public async Task AcceptAsync(string snapshotId, CancellationToken cancellationToken)
    {
        await inner.AcceptAsync(snapshotId, cancellationToken).ConfigureAwait(false);
        changed();
    }

    public async Task<GameSnapshot> CreateProfileAsync(DetectedGame game, string name,
        CancellationToken cancellationToken)
    {
        var result = await inner.CreateProfileAsync(game, name, cancellationToken).ConfigureAwait(false);
        changed();
        return result;
    }

    public async Task<GameSnapshot> ForkProfileAsync(string gameKey, string snapshotId, string name,
        CancellationToken cancellationToken)
    {
        var result = await inner.ForkProfileAsync(gameKey, snapshotId, name, cancellationToken).ConfigureAwait(false);
        changed();
        return result;
    }

    public async Task<ProfileSwitchResult> SwitchProfileAsync(DetectedGame game, string name,
        CancellationToken cancellationToken)
    {
        var result = await inner.SwitchProfileAsync(game, name, cancellationToken).ConfigureAwait(false);
        changed();
        return result;
    }

    public async Task RenameProfileAsync(string gameKey, string name, string newName,
        CancellationToken cancellationToken)
    {
        await inner.RenameProfileAsync(gameKey, name, newName, cancellationToken).ConfigureAwait(false);
        changed();
    }

    public async Task<int> DeleteProfileAsync(string gameKey, string name, CancellationToken cancellationToken)
    {
        var result = await inner.DeleteProfileAsync(gameKey, name, cancellationToken).ConfigureAwait(false);
        changed();
        return result;
    }

    public Task<RetentionPolicy> RetentionAsync(string gameKey, string profile, CancellationToken cancellationToken) =>
        inner.RetentionAsync(gameKey, profile, cancellationToken);

    public async Task<int> SetRetentionAsync(string gameKey, string profile, RetentionPolicy policy,
        CancellationToken cancellationToken)
    {
        var result = await inner.SetRetentionAsync(gameKey, profile, policy, cancellationToken).ConfigureAwait(false);
        if (result > 0)
        {
            changed();
        }

        return result;
    }

    public Task<IReadOnlyList<GameProfile>> ProfilesAsync(string gameKey, CancellationToken cancellationToken) =>
        inner.ProfilesAsync(gameKey, cancellationToken);

    public Task<IReadOnlyList<GameSnapshot>> ListAsync(string gameKey, CancellationToken cancellationToken) =>
        inner.ListAsync(gameKey, cancellationToken);

    public Task<IReadOnlyDictionary<string, GameSnapshot>> LatestAsync(CancellationToken cancellationToken) =>
        inner.LatestAsync(cancellationToken);

    public Task<IReadOnlyList<FileDifference>> DiffAsync(string? olderId, string newerId,
        CancellationToken cancellationToken) => inner.DiffAsync(olderId, newerId, cancellationToken);

    public Task<StorageFootprint> FootprintAsync(string gameKey, CancellationToken cancellationToken) =>
        inner.FootprintAsync(gameKey, cancellationToken);

    public Task<VaultSummary> SummaryAsync(CancellationToken cancellationToken) => inner.SummaryAsync(cancellationToken);

    public Task<IntegrityReport> CheckAsync(bool readData, CancellationToken cancellationToken) =>
        inner.CheckAsync(readData, cancellationToken);

    public Task<IReadOnlyList<GuardEvent>> GuardEventsAsync(CancellationToken cancellationToken) =>
        inner.GuardEventsAsync(cancellationToken);
}
