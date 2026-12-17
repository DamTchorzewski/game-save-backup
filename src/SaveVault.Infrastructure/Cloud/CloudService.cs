using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

using Microsoft.Extensions.Logging;

using SaveVault.Infrastructure.Platform;
using SaveVault.Storage;
using SaveVault.Storage.Crypto;
using SaveVault.Storage.Sync;

namespace SaveVault.Infrastructure.Cloud;

public enum CloudKind
{
    /// <summary>A folder: a second disk, a NAS share, a folder another sync client uploads.</summary>
    Folder,

    /// <summary>A folder on an rclone remote ("gdrive:SaveVault").</summary>
    Rclone,
}

/// <summary>
/// A place the encrypted vault goes, and the id of the cloud vault there (from its keys.json). Every place of one
/// SaveVault holds the same cloud vault (the same id and key), so any of them can restore everything.
/// </summary>
public sealed record CloudTarget(CloudKind Kind, string Location, Guid VaultId)
{
    /// <summary>
    /// Set on every place added after the first: names this machine's record of what was synced there, which must be
    /// apart from the other places' records. Null on the first place (the record named by the vault id, as before).
    /// </summary>
    public Guid? Destination { get; init; }

    /// <summary>The place in a form that tells two places apart: "Folder:D:\Backup", "Rclone:gdrive:SaveVault".</summary>
    [JsonIgnore]
    public string Key => $"{Kind}:{Location}";

    /// <summary>The file in the vault's sync folder that remembers what was synced with this place.</summary>
    [JsonIgnore]
    public string StateName => Destination is { } destination ? $"{VaultId:N}-{destination:N}" : VaultId.ToString("N");
}

/// <summary>The last sync, for the app and the watcher.</summary>
public sealed record CloudStatus
{
    public DateTimeOffset? LastAttempt { get; init; }

    public DateTimeOffset? LastSuccess { get; init; }

    public string? Error { get; init; }

    public int Snapshots { get; init; }

    public int Uploaded { get; init; }

    public int Downloaded { get; init; }

    /// <summary>The snapshots this place held after the last good sync, for the sync matrix.</summary>
    public IReadOnlyList<string> SnapshotIds { get; init; } = [];

    public long BytesUp { get; init; }

    public long BytesDown { get; init; }

    public bool Ok => Error is null && LastSuccess is not null;
}

/// <summary>cloud.json: the last sync of every place, by <see cref="CloudTarget.Key"/>.</summary>
public sealed record CloudStatusBook
{
    public Dictionary<string, CloudStatus> Destinations { get; init; } = new(StringComparer.Ordinal);

    /// <summary>A cloud.json written before several places existed: the status of the first place.</summary>
    public CloudStatus? Legacy { get; init; }

    public CloudStatus? Of(CloudTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return Destinations.GetValueOrDefault(target.Key) ?? (target.Destination is null ? Legacy : null);
    }
}

/// <summary>Opening a cloud: the keys there were not unlocked by what the user typed.</summary>
public sealed class CloudLockedException(string message) : VaultException(message);

/// <summary>
/// Setting up, unlocking and syncing the encrypted cloud copy (docs/cloud-sync.md). The vault key is kept for this
/// user on this machine so that automatic syncs need no passphrase.
/// </summary>
public sealed partial class CloudService(AppPaths paths, HttpClient http, TimeProvider time, ILogger<CloudService> logger)
{
    /// <summary>Files of the vault that machines change and that are merged line by line.</summary>
    public static readonly IReadOnlyList<string> MergedFiles = ["guard/accepted"];

    private readonly KeyCache _keys = new(paths.CloudKey);

    public RcloneTool Rclone { get; } = new(paths.Tools);

    /// <summary>The last sync of every place.</summary>
    public CloudStatusBook Statuses => Read(paths.CloudStatus);

    public CloudStatus? StatusOf(CloudTarget target) => Statuses.Of(target);

    /// <summary>Whether this machine holds the key for the target (else the user must unlock it).</summary>
    public bool IsUnlocked(CloudTarget target) => _keys.Load(target?.VaultId ?? Guid.Empty) is not null;

    /// <summary>The keys of a SaveVault cloud vault at the place, or null when there is none.</summary>
    public async Task<KeyFile?> FindAsync(CloudKind kind, string location, CancellationToken cancellationToken)
    {
        return await WithRemoteAsync(kind, location, async remote =>
        {
            var bytes = await remote.ReadAsync(Vault.KeysFile, cancellationToken).ConfigureAwait(false);
            return bytes is null ? null : KeyFile.Decode(bytes);
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Makes a new cloud vault: keys.json goes up, the key is kept here. Returns the recovery key to show once.</summary>
    public async Task<(CloudTarget Target, string RecoveryKey)> CreateAsync(CloudKind kind, string location,
        string passphrase, CancellationToken cancellationToken)
    {
        if (await FindAsync(kind, location, cancellationToken).ConfigureAwait(false) is not null)
        {
            throw new VaultException($"{location} already holds a SaveVault cloud vault; connect to it instead.");
        }

        var keys = CloudKeys.Create(passphrase, time);
        await WithRemoteAsync(kind, location, async remote =>
        {
            await remote.WriteAsync(Vault.KeysFile, keys.File.Encode(), cancellationToken).ConfigureAwait(false);
            return true;
        }, cancellationToken).ConfigureAwait(false);
        _keys.Save(keys.File.Id, keys.VaultKey);
        return (new CloudTarget(kind, location, keys.File.Id), keys.RecoveryKey);
    }

    /// <summary>Unlocks an existing cloud vault with its passphrase or its recovery key.</summary>
    /// <exception cref="CloudLockedException">Neither unlocks it.</exception>
    public async Task<CloudTarget> ConnectAsync(CloudKind kind, string location, string secret,
        CancellationToken cancellationToken)
    {
        var file = await FindAsync(kind, location, cancellationToken).ConfigureAwait(false)
            ?? throw new VaultException($"There is no SaveVault cloud vault in {location}.");
        var key = CloudKeys.UnlockWithRecovery(file, secret)
            ?? (secret.Length >= CloudKeys.MinimumPassphrase ? CloudKeys.Unlock(file, secret) : null)
            ?? throw new CloudLockedException("That passphrase or recovery key does not unlock this cloud vault.");
        _keys.Save(file.Id, key);
        return new CloudTarget(kind, location, file.Id);
    }

    /// <summary>
    /// Adds another place for the same cloud vault: its keys.json is copied from a place that has it, so the passphrase
    /// and the recovery key unlock both. A place that already holds this cloud vault (set up from another computer) is
    /// simply connected; one that holds another SaveVault cloud vault is refused.
    /// </summary>
    public async Task<CloudTarget> AddDestinationAsync(CloudTarget existing, CloudKind kind, string location,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(existing);
        if (!IsUnlocked(existing))
        {
            throw new CloudLockedException("This machine does not hold the cloud key; unlock the cloud again first.");
        }

        var keys = await FindAsync(existing.Kind, existing.Location, cancellationToken).ConfigureAwait(false);
        if (keys is null || keys.Id != existing.VaultId)
        {
            throw new VaultException($"{existing.Location} cannot be read now; the new place needs the keys kept there.");
        }

        var there = await FindAsync(kind, location, cancellationToken).ConfigureAwait(false);
        if (there is not null && there.Id != existing.VaultId)
        {
            throw new VaultException($"{location} already holds another SaveVault cloud vault; choose an empty place.");
        }

        if (there is null)
        {
            await WithRemoteAsync(kind, location, async remote =>
            {
                await remote.WriteAsync(Vault.KeysFile, keys.Encode(), cancellationToken).ConfigureAwait(false);
                return true;
            }, cancellationToken).ConfigureAwait(false);
        }

        return new CloudTarget(kind, location, existing.VaultId) { Destination = Guid.NewGuid() };
    }

    /// <summary>Forgets the key on this machine and every place's status. The cloud copies stay.</summary>
    public void Disconnect()
    {
        _keys.Delete();
        File.Delete(paths.CloudStatus);
    }

    /// <summary>Forgets one place's status (the place was removed); the files there stay.</summary>
    public void Forget(CloudTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var book = Statuses;
        if (book.Destinations.Remove(target.Key) | (target.Destination is null && book.Legacy is not null))
        {
            Write(book with { Legacy = target.Destination is null ? null : book.Legacy });
        }
    }

    /// <summary>Syncs the vault with the cloud and records the outcome in cloud.json.</summary>
    public async Task<SyncResult> SyncAsync(string vaultPath, CloudTarget target, IProgress<SyncProgress>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(target);
        var started = time.GetUtcNow();
        try
        {
            var key = _keys.Load(target.VaultId)
                ?? throw new CloudLockedException("This machine does not hold the cloud key; unlock the cloud again.");
            var result = await WithRemoteAsync(target.Kind, target.Location, async remote =>
            {
                var file = await remote.ReadAsync(Vault.KeysFile, cancellationToken).ConfigureAwait(false);
                if (file is null || KeyFile.Decode(file).Id != target.VaultId)
                {
                    throw new VaultException(
                        $"{remote.Name} no longer holds the cloud vault set up here. Nothing was changed.");
                }

                using var cipher = new FileCipher(key);
                // A new computer has no vault yet: the cloud fills an empty one.
                var options = new VaultOptions { LockTimeout = TimeSpan.FromMinutes(2), Time = time };
                using var vault = Vault.Exists(vaultPath) ? Vault.Open(vaultPath, options) : Vault.Create(vaultPath, options);
                return await vault.SyncAsync(remote, cipher, target.VaultId,
                    new SyncOptions { MergedFiles = MergedFiles, Progress = progress, StateName = target.StateName },
                    cancellationToken).ConfigureAwait(false);
            }, cancellationToken).ConfigureAwait(false);
            Write(target, new CloudStatus
            {
                SnapshotIds = result.SnapshotIds,
                LastAttempt = started,
                LastSuccess = time.GetUtcNow(),
                Snapshots = result.Snapshots,
                Uploaded = result.Uploaded,
                Downloaded = result.Downloaded,
                BytesUp = result.BytesUp,
                BytesDown = result.BytesDown,
            });
            LogSynced(logger, target.Location, result.Uploaded, result.Downloaded);
            return result;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Write(target, (StatusOf(target) ?? new CloudStatus()) with { LastAttempt = started, Error = ex.Message });
            LogFailed(logger, ex, target.Location);
            throw;
        }
    }

    /// <summary>The user's rclone remotes, with rclone downloaded first if needed.</summary>
    public async Task<IReadOnlyList<string>> ListRemotesAsync(CancellationToken cancellationToken)
    {
        var executable = await Rclone.EnsureAsync(http, null, cancellationToken).ConfigureAwait(false);
        await using var daemon = await RcloneDaemon.StartAsync(executable, cancellationToken).ConfigureAwait(false);
        return await daemon.ListRemotesAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<T> WithRemoteAsync<T>(CloudKind kind, string location, Func<IRemoteStore, Task<T>> action,
        CancellationToken cancellationToken)
    {
        if (kind == CloudKind.Folder)
        {
            return await action(new FolderRemote(location)).ConfigureAwait(false);
        }

        var executable = await Rclone.EnsureAsync(http, null, cancellationToken).ConfigureAwait(false);
        await using var daemon = await RcloneDaemon.StartAsync(executable, cancellationToken).ConfigureAwait(false);
        using var remote = new RcloneRemote(daemon, location);
        return await action(remote).ConfigureAwait(false);
    }

    private void Write(CloudTarget target, CloudStatus status)
    {
        var book = Statuses;
        book.Destinations[target.Key] = status;
        Write(target.Destination is null ? book with { Legacy = null } : book);
    }

    private void Write(CloudStatusBook book)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(paths.CloudStatus)!);
        var temp = paths.CloudStatus + ".tmp";
        File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(book, CloudJson.Default.CloudStatusBook));
        File.Move(temp, paths.CloudStatus, overwrite: true);
    }

    /// <summary>cloud.json; one written by 1.0 (a single status) is read as the first place's.</summary>
    public static CloudStatusBook Read(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return new CloudStatusBook();
            }

            var bytes = File.ReadAllBytes(path);
            using var document = JsonDocument.Parse(bytes);
            if (document.RootElement.TryGetProperty(nameof(CloudStatusBook.Destinations), out _))
            {
                var book = JsonSerializer.Deserialize(bytes, CloudJson.Default.CloudStatusBook) ?? new CloudStatusBook();
                return book with { Destinations = new Dictionary<string, CloudStatus>(book.Destinations, StringComparer.Ordinal) };
            }

            return new CloudStatusBook { Legacy = JsonSerializer.Deserialize(bytes, CloudJson.Default.CloudStatus) };
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            return new CloudStatusBook();
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Synced with {Location}: {Uploaded} up, {Downloaded} down")]
    private static partial void LogSynced(ILogger logger, string location, int uploaded, int downloaded);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Sync with {Location} failed")]
    private static partial void LogFailed(ILogger logger, Exception exception, string location);
}

/// <summary>
/// The cloud vault key on this machine: DPAPI for the current user on Windows; a file only the owner can read on
/// Linux, as with ssh keys (the Steam Deck has no keyring in Game Mode).
/// </summary>
internal sealed class KeyCache(string path)
{
    private static readonly byte[] Entropy = "SaveVault cloud key v1"u8.ToArray();

    public void Save(Guid id, byte[] key)
    {
        byte[] payload = [.. id.ToByteArray(), .. key];
        var bytes = OperatingSystem.IsWindows()
            ? ProtectedData.Protect(payload, Entropy, DataProtectionScope.CurrentUser)
            : payload;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        File.Delete(temp);
        if (!OperatingSystem.IsWindows())
        {
            using var handle = File.Create(temp);
            File.SetUnixFileMode(temp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        File.WriteAllBytes(temp, bytes);
        File.Move(temp, path, overwrite: true);
    }

    /// <returns>The key, when one is kept for this cloud vault.</returns>
    public byte[]? Load(Guid id)
    {
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            var bytes = File.ReadAllBytes(path);
            var payload = OperatingSystem.IsWindows()
                ? ProtectedData.Unprotect(bytes, Entropy, DataProtectionScope.CurrentUser)
                : bytes;
            return payload.Length == 16 + FileCipher.KeySize && new Guid(payload.AsSpan(0, 16)) == id
                ? payload[16..]
                : null;
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    public void Delete() => File.Delete(path);
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(CloudStatus))]
[JsonSerializable(typeof(CloudStatusBook))]
internal sealed partial class CloudJson : JsonSerializerContext;
