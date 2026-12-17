using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

using SaveVault.Application.Games;
using SaveVault.Application.Saves;
using SaveVault.Domain.Games;
using SaveVault.Infrastructure.Cloud;
using SaveVault.Infrastructure.Platform;
using SaveVault.Infrastructure.Saves;
using SaveVault.Storage;

namespace SaveVault.Infrastructure.Tests;

/// <summary>Two machines (each with its own data folder) and a shared folder as the cloud.</summary>
public sealed class CloudServiceTests : IDisposable
{
    private const string Passphrase = "lantern in the tide";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "savevault-tests", Guid.NewGuid().ToString("N"));
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 15, 20, 0, 0, TimeSpan.Zero));
    private readonly HttpClient _http = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string Cloud => Path.Combine(_root, "cloud");

    private AppPaths Machine(string name) => new(Path.Combine(_root, name), Path.Combine(_root, name + "-cache"));

    private CloudService Service(AppPaths paths) => new(paths, _http, _time, NullLogger<CloudService>.Instance);

    private async Task<(DetectedGame Game, string SaveFolder)> BackUp(AppPaths paths, byte fill)
    {
        var saves = Path.Combine(_root, paths.Data + "-saves");
        Directory.CreateDirectory(saves);
        await File.WriteAllBytesAsync(Path.Combine(saves, "slot.sav"),
            [.. "GVAS"u8, .. Enumerable.Repeat(fill, 40_000)], Ct);
        var game = new DetectedGame("Hollow Lantern", null, [new SaveLocation(PathText.Normalize(saves), SaveKind.Save, true)]);
        await new VaultSaveStore(paths.DefaultVault).BackupAsync(game, SnapshotReason.Manual, Ct);
        return (game, saves);
    }

    [Fact]
    public async Task A_second_machine_unlocks_the_cloud_with_the_passphrase_and_gets_the_saves()
    {
        var a = Machine("a");
        var b = Machine("b");
        var (game, _) = await BackUp(a, 7);
        var (target, recovery) = await Service(a).CreateAsync(CloudKind.Folder, Cloud, Passphrase, Ct);
        Assert.True(Service(a).IsUnlocked(target));
        await Service(a).SyncAsync(a.DefaultVault, target, null, Ct);

        Assert.False(Service(b).IsUnlocked(target));
        await Assert.ThrowsAsync<CloudLockedException>(() => Service(b).ConnectAsync(CloudKind.Folder, Cloud, "wrong passphrase", Ct));
        var connected = await Service(b).ConnectAsync(CloudKind.Folder, Cloud, Passphrase, Ct);
        using (Vault.Create(b.DefaultVault))
        {
        }

        var result = await Service(b).SyncAsync(b.DefaultVault, connected, null, Ct);

        Assert.Equal(target, connected);
        Assert.Equal(1, result.Snapshots);
        var history = await new VaultSaveStore(b.DefaultVault).ListAsync(GameKey.Of(game), Ct);
        Assert.Single(history);
        var status = Service(b).StatusOf(connected)!;
        Assert.True(status.Ok);
        Assert.Equal(result.Downloaded, status.Downloaded);

        // The recovery key unlocks it too, typed sloppily.
        Assert.Equal(target, await Service(Machine("c")).ConnectAsync(CloudKind.Folder, Cloud, recovery.ToLowerInvariant(), Ct));
    }

    [Fact]
    public async Task Setting_up_over_an_existing_cloud_vault_is_refused()
    {
        await Service(Machine("a")).CreateAsync(CloudKind.Folder, Cloud, Passphrase, Ct);
        await Assert.ThrowsAsync<VaultException>(() => Service(Machine("b")).CreateAsync(CloudKind.Folder, Cloud, Passphrase, Ct));
    }

    [Fact]
    public async Task A_cloud_replaced_by_another_vault_is_not_synced_and_the_failure_is_recorded()
    {
        var a = Machine("a");
        await BackUp(a, 3);
        var (target, _) = await Service(a).CreateAsync(CloudKind.Folder, Cloud, Passphrase, Ct);
        Directory.Delete(Cloud, recursive: true);
        await Service(Machine("other")).CreateAsync(CloudKind.Folder, Cloud, Passphrase, Ct);

        await Assert.ThrowsAsync<VaultException>(() => Service(a).SyncAsync(a.DefaultVault, target, null, Ct));

        var status = Service(a).StatusOf(target)!;
        Assert.False(status.Ok);
        Assert.Contains("no longer holds", status.Error, StringComparison.Ordinal);
        Assert.Equal(["keys.json"], Directory.EnumerateFiles(Cloud, "*", SearchOption.AllDirectories).Select(Path.GetFileName));
    }

    [Fact]
    public async Task Disconnecting_forgets_the_key_but_leaves_the_cloud()
    {
        var a = Machine("a");
        var (target, _) = await Service(a).CreateAsync(CloudKind.Folder, Cloud, Passphrase, Ct);
        Service(a).Disconnect();

        Assert.False(Service(a).IsUnlocked(target));
        await Assert.ThrowsAsync<CloudLockedException>(() => Service(a).SyncAsync(a.DefaultVault, target, null, Ct));
        Assert.True(File.Exists(Path.Combine(Cloud, "keys.json")));
    }

    [Fact]
    public async Task A_second_place_unlocks_with_the_same_passphrase_and_keeps_its_own_sync_record()
    {
        var a = Machine("a");
        await BackUp(a, 5);
        var nas = Path.Combine(_root, "nas");
        var (cloud, _) = await Service(a).CreateAsync(CloudKind.Folder, Cloud, Passphrase, Ct);
        var second = await Service(a).AddDestinationAsync(cloud, CloudKind.Folder, nas, Ct);

        await Service(a).SyncAsync(a.DefaultVault, cloud, null, Ct);

        Assert.Equal(cloud.VaultId, second.VaultId);
        Assert.NotEqual(cloud.StateName, second.StateName);
        Assert.True(Service(a).StatusOf(cloud)!.Ok);
        Assert.Null(Service(a).StatusOf(second));
        var result = await Service(a).SyncAsync(a.DefaultVault, second, null, Ct);
        Assert.True(result.Uploaded > 0);
        Assert.True(Service(a).StatusOf(second)!.Ok);
        Assert.Single(Service(a).StatusOf(second)!.SnapshotIds);

        // A machine that only knows the second place unlocks it with the passphrase.
        var b = Machine("b");
        Assert.Equal(cloud.VaultId, (await Service(b).ConnectAsync(CloudKind.Folder, nas, Passphrase, Ct)).VaultId);

        Service(a).Forget(second);
        Assert.Null(Service(a).StatusOf(second));
        Assert.NotNull(Service(a).StatusOf(cloud));
    }

    [Fact]
    public async Task A_place_holding_another_cloud_vault_is_not_added()
    {
        var a = Machine("a");
        var other = Path.Combine(_root, "other");
        var (cloud, _) = await Service(a).CreateAsync(CloudKind.Folder, Cloud, Passphrase, Ct);
        await Service(Machine("b")).CreateAsync(CloudKind.Folder, other, Passphrase, Ct);

        await Assert.ThrowsAsync<VaultException>(() => Service(a).AddDestinationAsync(cloud, CloudKind.Folder, other, Ct));
    }

    [Fact]
    public async Task A_status_written_by_one_dot_oh_counts_as_the_first_place()
    {
        var a = Machine("a");
        var (cloud, _) = await Service(a).CreateAsync(CloudKind.Folder, Cloud, Passphrase, Ct);
        Directory.CreateDirectory(Path.GetDirectoryName(a.CloudStatus)!);
        await File.WriteAllTextAsync(a.CloudStatus, """{"LastSuccess":"2026-12-15T19:00:00+00:00","Snapshots":4}""", Ct);

        Assert.Equal(4, Service(a).StatusOf(cloud)!.Snapshots);
        Assert.Null(Service(a).StatusOf(cloud with { Location = "elsewhere", Destination = Guid.NewGuid() }));
    }

    [Fact]
    public void An_rclone_download_that_does_not_match_the_pinned_sum_is_not_installed()
    {
        var tool = new RcloneTool(Path.Combine(_root, "tools"));
        Assert.Throws<InvalidDataException>(() => tool.Install([1, 2, 3], RcloneTool.Platform));
        Assert.False(tool.IsInstalled);
    }

    /// <summary>
    /// The real rclone against a local folder. CI sets SAVEVAULT_RCLONE_TESTS=1, which downloads the pinned release
    /// and so also checks the pinned checksum for the runner's platform.
    /// </summary>
    [Fact]
    public async Task Sync_through_rclone_reaches_another_machine()
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("SAVEVAULT_RCLONE_TESTS") == "1",
            "Set SAVEVAULT_RCLONE_TESTS=1 to download rclone and run this.");
        var a = Machine("a");
        var b = Machine("b");
        var shared = Path.Combine(Path.GetTempPath(), "savevault-rclone-tool");
        var executable = await new RcloneTool(shared).EnsureAsync(_http, null, Ct);
        foreach (var machine in new[] { a, b })
        {
            var tool = new RcloneTool(machine.Tools);
            Directory.CreateDirectory(Path.GetDirectoryName(tool.Executable)!);
            File.Copy(executable, tool.Executable, overwrite: true);
        }

        var (game, _) = await BackUp(a, 5);
        var (target, _) = await Service(a).CreateAsync(CloudKind.Rclone, Cloud, Passphrase, Ct);
        var up = await Service(a).SyncAsync(a.DefaultVault, target, null, Ct);
        var connected = await Service(b).ConnectAsync(CloudKind.Rclone, Cloud, Passphrase, Ct);
        using (Vault.Create(b.DefaultVault))
        {
        }

        var down = await Service(b).SyncAsync(b.DefaultVault, connected, null, Ct);

        Assert.Equal(up.Uploaded, down.Downloaded);
        Assert.Single(await new VaultSaveStore(b.DefaultVault).ListAsync(GameKey.Of(game), Ct));
        Assert.Equal(0, (await Service(a).SyncAsync(a.DefaultVault, target, null, Ct)).Uploaded);
    }

    public void Dispose()
    {
        _http.Dispose();
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}
