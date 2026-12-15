using Microsoft.Extensions.Logging;

using SaveVault.Application.Saves;
using SaveVault.Domain.Games;
using SaveVault.Infrastructure.Cloud;
using SaveVault.Infrastructure.Settings;
using SaveVault.Storage.Sync;

namespace SaveVault.Desktop.Services;

/// <summary>The cloud copy as the app sees it: where it is, how the last sync went, and the steps of setting it up.</summary>
public interface ICloud
{
    CloudTarget? Target { get; }

    CloudStatus? Status { get; }

    bool IsUnlocked { get; }

    bool IsSyncing { get; }

    /// <summary>A sync started or ended, here or in the watcher.</summary>
    event Action? Changed;

    Task<IReadOnlyList<string>> ListRemotesAsync(CancellationToken cancellationToken);

    Task<bool> HasVaultAsync(CloudKind kind, string location, CancellationToken cancellationToken);

    /// <summary>Creates the cloud vault and saves it in the settings; returns the recovery key.</summary>
    Task<string> CreateAsync(CloudKind kind, string location, string passphrase, CancellationToken cancellationToken);

    /// <summary>Unlocks an existing cloud vault and saves it in the settings.</summary>
    Task ConnectAsync(CloudKind kind, string location, string secret, CancellationToken cancellationToken);

    Task<SyncResult> SyncAsync(IProgress<SyncProgress>? progress, CancellationToken cancellationToken);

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

    public CloudTarget? Target => settings.Load().Cloud;

    public CloudStatus? Status => service.Status;

    public bool IsUnlocked => Target is { } target && service.IsUnlocked(target);

    public bool IsSyncing => _gate.CurrentCount == 0;

    public Task<IReadOnlyList<string>> ListRemotesAsync(CancellationToken cancellationToken) =>
        service.ListRemotesAsync(cancellationToken);

    public async Task<bool> HasVaultAsync(CloudKind kind, string location, CancellationToken cancellationToken) =>
        await service.FindAsync(kind, location, cancellationToken).ConfigureAwait(false) is not null;

    public async Task<string> CreateAsync(CloudKind kind, string location, string passphrase,
        CancellationToken cancellationToken)
    {
        var (target, recovery) = await service.CreateAsync(kind, location, passphrase, cancellationToken).ConfigureAwait(false);
        settings.Save(settings.Load() with { Cloud = target });
        Changed?.Invoke();
        return recovery;
    }

    public async Task ConnectAsync(CloudKind kind, string location, string secret, CancellationToken cancellationToken)
    {
        var target = await service.ConnectAsync(kind, location, secret, cancellationToken).ConfigureAwait(false);
        settings.Save(settings.Load() with { Cloud = target });
        Changed?.Invoke();
    }

    public async Task<SyncResult> SyncAsync(IProgress<SyncProgress>? progress, CancellationToken cancellationToken)
    {
        var target = Target ?? throw new InvalidOperationException("No cloud is set up.");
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

    public void RequestSync()
    {
        if (Target is null || !IsUnlocked || !settings.Load().SyncAfterBackup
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
                // cloud.json has the error; the settings card and the game page show it.
                LogBackgroundSyncFailed(logger, ex);
            }
        });
    }

    public void Disconnect()
    {
        service.Disconnect();
        settings.Save(settings.Load() with { Cloud = null });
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
