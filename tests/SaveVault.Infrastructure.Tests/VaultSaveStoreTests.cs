using SaveVault.Application.Games;
using SaveVault.Application.Saves;
using SaveVault.Domain.Games;
using SaveVault.Domain.Guard;
using SaveVault.Infrastructure.Saves;
using SaveVault.Storage;

namespace SaveVault.Infrastructure.Tests;

/// <summary>Game histories on a real vault: a folder location and a single-file location side by side.</summary>
public sealed class VaultSaveStoreTests : IDisposable
{
    private readonly string _root =
        PathText.Normalize(Path.Combine(Path.GetTempPath(), "savevault-tests", Guid.NewGuid().ToString("N")));

    private readonly VaultSaveStore _store;

    public VaultSaveStoreTests()
    {
        _store = new VaultSaveStore(Path.Combine(_root, "vault"));
        Directory.CreateDirectory(Folder);
        Directory.CreateDirectory(Path.Combine(_root, "docs"));
        Write("Saves/slot1.sav", "level 1");
        Write("Saves/sub/meta.json", "{}");
        Write("docs/settings.ini", "volume=5");
        Write("docs/unrelated.txt", "not a save");
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string Folder => PathText.Join(_root, "Saves");

    private DetectedGame Game => new("Hollow Depths", null,
    [
        new SaveLocation(Folder, SaveKind.Save, IsDirectory: true),
        new SaveLocation(PathText.Join(_root, "docs", "settings.ini"), SaveKind.Config, IsDirectory: false),
    ]);

    [Fact]
    public async Task Backup_change_and_restore_put_every_file_back_after_a_safety_snapshot()
    {
        var first = await _store.BackupAsync(Game, SnapshotReason.Manual, Ct);
        Write("Saves/slot1.sav", "level 9");
        Write("Saves/slot2.sav", "new slot");
        Write("docs/settings.ini", "volume=1");
        File.Delete(Path.Combine(Folder, "sub", "meta.json"));

        var restore = await _store.RestoreAsync(Game, first.Snapshot.Id, Ct);

        Assert.Equal("level 1", Read("Saves/slot1.sav"));
        Assert.Equal("{}", Read("Saves/sub/meta.json"));
        Assert.False(File.Exists(Path.Combine(Folder, "slot2.sav")));
        Assert.Equal("volume=5", Read("docs/settings.ini"));
        Assert.Equal("not a save", Read("docs/unrelated.txt"));
        Assert.NotNull(restore.SafetySnapshot);
        Assert.Equal(SnapshotReason.Safety, restore.SafetySnapshot.Reason);

        // The safety snapshot undoes the restore.
        await _store.RestoreAsync(Game, restore.SafetySnapshot.Id, Ct);
        Assert.Equal("level 9", Read("Saves/slot1.sav"));
        Assert.Equal("new slot", Read("Saves/slot2.sav"));
        Assert.Equal("volume=1", Read("docs/settings.ini"));
    }

    [Fact]
    public async Task History_is_per_game_newest_first_and_unchanged_saves_add_nothing()
    {
        await _store.BackupAsync(Game, SnapshotReason.Manual, Ct);
        var again = await _store.BackupAsync(Game, SnapshotReason.Automatic, Ct);
        Write("Saves/slot1.sav", "level 2");
        var second = await _store.BackupAsync(Game, SnapshotReason.Automatic, Ct);
        await _store.BackupAsync(Game with { Title = "Other Game" }, SnapshotReason.Manual, Ct);

        var history = await _store.ListAsync(GameKey.Of("Hollow Depths"), Ct);

        Assert.True(again.Unchanged);
        Assert.Equal(2, history.Count);
        Assert.Equal(second.Snapshot.Id, history[0].Id);
        Assert.Equal(SnapshotReason.Automatic, history[0].Reason);
        Assert.Equal(3, history[0].Files);
        var latest = await _store.LatestAsync(Ct);
        Assert.Equal([GameKey.Of("Hollow Depths"), GameKey.Of("Other Game")], latest.Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Diff_names_files_by_their_full_path()
    {
        var first = await _store.BackupAsync(Game, SnapshotReason.Manual, Ct);
        Write("Saves/slot1.sav", "level 2!");
        Write("Saves/slot3.sav", "x");
        Write("docs/settings.ini", "volume=7");
        var second = await _store.BackupAsync(Game, SnapshotReason.Manual, Ct);

        var diff = await _store.DiffAsync(first.Snapshot.Id, second.Snapshot.Id, Ct);
        var all = await _store.DiffAsync(null, first.Snapshot.Id, Ct);

        Assert.Equal(
        [
            (PathText.Join(Folder, "slot1.sav"), ChangeType.Modified),
            (PathText.Join(Folder, "slot3.sav"), ChangeType.Added),
            (PathText.Join(_root, "docs", "settings.ini"), ChangeType.Modified),
        ], diff.OrderBy(d => d.Path, StringComparer.Ordinal).Select(d => (d.Path, d.Change)));
        Assert.All(all, d => Assert.Equal(ChangeType.Added, d.Change));
        Assert.Equal(3, all.Count);
    }

    [Fact]
    public async Task A_snapshot_of_another_game_is_never_restored_over_this_one()
    {
        var other = await _store.BackupAsync(Game with { Title = "Other Game" }, SnapshotReason.Manual, Ct);

        await Assert.ThrowsAsync<VaultException>(() => _store.RestoreAsync(Game, other.Snapshot.Id, Ct));
    }

    [Fact]
    public async Task A_game_without_saves_on_disk_is_not_backed_up()
    {
        var gone = new DetectedGame("Gone", null, [new SaveLocation(PathText.Join(_root, "nope"), SaveKind.Save, true)]);

        await Assert.ThrowsAsync<VaultException>(() => _store.BackupAsync(gone, SnapshotReason.Manual, Ct));
        Assert.Empty(await _store.ListAsync(GameKey.Of("Gone"), Ct));
    }

    [Fact]
    public async Task Footprint_counts_shared_data_once_and_the_summary_adds_up()
    {
        Write("Saves/big.sav", new string('x', 200_000) + Guid.NewGuid());
        await _store.BackupAsync(Game, SnapshotReason.Manual, Ct);
        Write("Saves/slot1.sav", "level 2");
        await _store.BackupAsync(Game, SnapshotReason.Manual, Ct);

        var footprint = await _store.FootprintAsync(GameKey.Of("Hollow Depths"), Ct);
        var summary = await _store.SummaryAsync(Ct);

        Assert.True(footprint.Logical > 400_000);
        Assert.True(footprint.Stored < footprint.Logical / 4);
        Assert.True(footprint.Saved > 0.75);
        Assert.Equal((2, 1), (summary.Snapshots, summary.Games));
        Assert.Equal(footprint, summary.Footprint);
        Assert.True((await _store.CheckAsync(readData: true, Ct)).Healthy);
        Assert.Equal(0, (await _store.CleanupAsync(Ct)).BytesFreed);
    }

    [Fact]
    public async Task An_empty_vault_has_an_empty_summary()
    {
        var summary = await _store.SummaryAsync(Ct);

        Assert.False(summary.Exists);
        Assert.Equal(StorageFootprint.Empty, await _store.FootprintAsync("x", Ct));
    }

    [Fact]
    public void Root_names_are_stable_and_differ_per_location()
    {
        Assert.Equal(VaultSaveStore.RootName("/a/b"), VaultSaveStore.RootName("/a/b/"));
        Assert.NotEqual(VaultSaveStore.RootName("/a/b"), VaultSaveStore.RootName("/a/c"));
    }

    [Fact]
    public async Task The_guard_flags_a_zeroed_save_keeps_it_and_compares_the_next_one_with_the_last_good()
    {
        File.WriteAllBytes(Path.Combine(Folder, "slot1.sav"), [.. "GVAS"u8, .. new byte[200_000].Select((_, i) => (byte)(i % 251))]);
        var good = await _store.BackupAsync(Game, SnapshotReason.Automatic, Ct);
        Assert.Equal(GuardVerdict.Good, good.Snapshot.Guard);

        File.WriteAllBytes(Path.Combine(Folder, "slot1.sav"), new byte[200_004]);
        var zeroed = await _store.BackupAsync(Game, SnapshotReason.Automatic, Ct);
        Assert.Equal(GuardVerdict.Suspicious, zeroed.Snapshot.Guard);
        Assert.Contains(zeroed.Snapshot.GuardFindings, f => f.Rule == GuardRule.ZeroFilled);

        // Still zeroed: compared with the last good snapshot, not with the flagged one, so it stays flagged.
        Write("Saves/slot2.sav", "another slot");
        var again = await _store.BackupAsync(Game, SnapshotReason.Automatic, Ct);
        Assert.Equal(GuardVerdict.Suspicious, again.Snapshot.Guard);

        var events = await _store.GuardEventsAsync(Ct);
        Assert.Equal([again.Snapshot.Id, zeroed.Snapshot.Id], events.Select(e => e.Snapshot.Id));
        Assert.All(events, e => Assert.Equal("Hollow Depths", e.Title));

        await _store.AcceptAsync(again.Snapshot.Id, Ct);
        var history = await _store.ListAsync(GameKey.Of(Game), Ct);
        Assert.Equal(GuardVerdict.Accepted, history[0].Guard);
        Assert.Equal(GuardVerdict.Suspicious, history[1].Guard);
        Assert.True(history[0].IsTrusted);

        // The accepted snapshot is the new baseline: the same files are good now.
        Write("Saves/slot2.sav", "another slot, saved again");
        var next = await _store.BackupAsync(Game, SnapshotReason.Automatic, Ct);
        Assert.Equal(GuardVerdict.Good, next.Snapshot.Guard);
    }

    [Fact]
    public async Task A_truncated_save_is_flagged_against_a_snapshot_taken_before_the_guard_existed()
    {
        File.WriteAllBytes(Path.Combine(Folder, "slot1.sav"), new byte[300_000].Select((_, i) => (byte)(1 + (i % 200))).ToArray());
        await _store.BackupAsync(Game, SnapshotReason.Manual, Ct);
        File.WriteAllBytes(Path.Combine(Folder, "slot1.sav"), [1, 2, 3]);

        var cut = await _store.BackupAsync(Game, SnapshotReason.Manual, Ct);

        Assert.Contains(cut.Snapshot.GuardFindings, f => f.Rule == GuardRule.Truncated && f.File!.EndsWith("/slot1.sav", StringComparison.Ordinal));
    }

    private void Write(string relative, string text)
    {
        var path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private string Read(string relative) => File.ReadAllText(Path.Combine(_root, relative));

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}
