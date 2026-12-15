using SaveVault.Storage.Snapshots;

namespace SaveVault.Storage.Tests;

public sealed class VaultTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    [Fact]
    public async Task Backup_then_restore_returns_the_same_files()
    {
        using var temp = new TempDir();
        var files = new Dictionary<string, byte[]>
        {
            ["slot1.sav"] = Data.SaveLike(50_000, 1),
            ["profiles/main/settings.ini"] = "volume=7"u8.ToArray(),
            ["empty.dat"] = [],
        };
        FileTree.Write(temp.Sub("live"), files);
        using var vault = Vault.Create(temp.Sub("vault"), Data.Options());

        var backup = await vault.BackupAsync(new BackupRequest([new BackupSource("saves", temp.Sub("live"))]), None);
        var result = await vault.RestoreAsync(backup.Id, [new RestoreTarget("saves", temp.Sub("restored"))], None);

        FileTree.AssertEqual(files, FileTree.Read(temp.Sub("restored")));
        Assert.Equal(3, result.Written);
        Assert.Equal(3, backup.Snapshot.FileCount);
    }

    [Fact]
    public async Task A_second_backup_of_the_same_files_stores_nothing_new()
    {
        using var temp = new TempDir();
        FileTree.Write(temp.Sub("live"), new Dictionary<string, byte[]> { ["a.sav"] = Data.Random(200_000, 3) });
        using var vault = Vault.Create(temp.Sub("vault"), Data.Options());
        var request = new BackupRequest([new BackupSource("saves", temp.Sub("live"))]);

        var first = await vault.BackupAsync(request, None);
        var second = await vault.BackupAsync(request, None);

        Assert.True(first.Stats.NewChunks > 0);
        Assert.Equal(0, second.Stats.NewChunks);
        Assert.Equal(200_000, second.Stats.DeduplicatedBytes);
        Assert.NotEqual(first.Id, second.Id); // a new point in time, same content
    }

    [Fact]
    public async Task An_unchanged_backup_can_be_skipped()
    {
        using var temp = new TempDir();
        FileTree.Write(temp.Sub("live"), new Dictionary<string, byte[]> { ["a.sav"] = Data.Random(5000, 3) });
        using var vault = Vault.Create(temp.Sub("vault"), Data.Options());
        var source = new BackupSource("saves", temp.Sub("live"));
        var first = await vault.BackupAsync(new BackupRequest([source]), None);

        var again = await vault.BackupAsync(new BackupRequest([source]) { Parent = first.Id, SkipIfUnchanged = true }, None);

        Assert.True(again.Unchanged);
        Assert.Equal(first.Id, again.Id);
        Assert.Single(vault.ListSnapshots());
    }

    [Fact]
    public async Task A_small_edit_in_a_large_file_stores_only_the_changed_chunks()
    {
        using var temp = new TempDir();
        var live = temp.Sub("live");
        var save = Data.Random(1_000_000, 5);
        FileTree.Write(live, new Dictionary<string, byte[]> { ["world.sav"] = save });
        using var vault = Vault.Create(temp.Sub("vault"), Data.Options());
        await vault.BackupAsync(new BackupRequest([new BackupSource("saves", live)]), None);

        save[500_000] ^= 0xFF;
        FileTree.Write(live, new Dictionary<string, byte[]> { ["world.sav"] = save });
        var second = await vault.BackupAsync(new BackupRequest([new BackupSource("saves", live)]), None);

        Assert.InRange(second.Stats.NewBytesStored, 1, 3 * 8192);
    }

    [Fact]
    public async Task Restore_replaces_changed_files_and_removes_extraneous_ones()
    {
        using var temp = new TempDir();
        var live = temp.Sub("live");
        var original = new Dictionary<string, byte[]> { ["a.sav"] = Data.Random(3000, 1), ["b.sav"] = Data.Random(3000, 2) };
        FileTree.Write(live, original);
        using var vault = Vault.Create(temp.Sub("vault"), Data.Options());
        var backup = await vault.BackupAsync(new BackupRequest([new BackupSource("saves", live)]), None);

        File.WriteAllBytes(Path.Combine(live, "a.sav"), Data.Random(10, 9));
        File.WriteAllBytes(Path.Combine(live, "c.sav"), Data.Random(10, 10));
        var result = await vault.RestoreAsync(backup.Id, [new RestoreTarget("saves", live, ["c.sav", "a.sav", "b.sav"])],
            None);

        FileTree.AssertEqual(original, FileTree.Read(live));
        Assert.Equal(new RestoreResult(Written: 1, Unchanged: 1, Deleted: 1), result);
    }

    [Fact]
    public async Task Restore_keeps_the_modification_time()
    {
        using var temp = new TempDir();
        var live = temp.Sub("live");
        FileTree.Write(live, new Dictionary<string, byte[]> { ["a.sav"] = [1, 2, 3] });
        var time = new DateTime(2024, 5, 6, 7, 8, 9, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(Path.Combine(live, "a.sav"), time);
        using var vault = Vault.Create(temp.Sub("vault"), Data.Options());
        var backup = await vault.BackupAsync(new BackupRequest([new BackupSource("saves", live)]), None);

        await vault.RestoreAsync(backup.Id, [new RestoreTarget("saves", temp.Sub("out"))], None);

        Assert.Equal(time, File.GetLastWriteTimeUtc(Path.Combine(temp.Sub("out"), "a.sav")));
    }

    [Fact]
    public async Task A_missing_source_folder_is_a_warning_not_a_failure()
    {
        using var temp = new TempDir();
        using var vault = Vault.Create(temp.Sub("vault"), Data.Options());

        var backup = await vault.BackupAsync(
            new BackupRequest([new BackupSource("saves", Path.Combine(temp.Path, "nope"))]), None);

        Assert.Single(backup.Snapshot.Warnings);
        Assert.Equal(0, backup.Snapshot.FileCount);
    }

    [Fact]
    public async Task Explicit_file_lists_back_up_only_those_files()
    {
        using var temp = new TempDir();
        var live = temp.Sub("live");
        FileTree.Write(live, new Dictionary<string, byte[]> { ["keep/a.sav"] = [1], ["skip.log"] = [2] });
        using var vault = Vault.Create(temp.Sub("vault"), Data.Options());

        var backup = await vault.BackupAsync(new BackupRequest([new BackupSource("saves", live, ["keep\\a.sav"])]), None);

        Assert.Equal(["keep/a.sav"], backup.Snapshot.Roots[0].Files.Select(f => f.Path));
    }

    [Fact]
    public async Task Snapshots_carry_tags_meta_and_parent_and_list_oldest_first()
    {
        using var temp = new TempDir();
        var live = temp.Sub("live");
        FileTree.Write(live, new Dictionary<string, byte[]> { ["a"] = [1] });
        var clock = new ManualClock(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        using var vault = Vault.Create(temp.Sub("vault"), Data.Options() with { Time = clock });
        var first = await vault.BackupAsync(new BackupRequest([new BackupSource("s", live)]), None);
        clock.Advance(TimeSpan.FromHours(1));

        var second = await vault.BackupAsync(new BackupRequest([new BackupSource("s", live)])
        {
            Parent = first.Id,
            Tags = ["safety"],
            Meta = new Dictionary<string, string> { ["game"] = "hollow-knight" },
        }, None);

        var listed = vault.ListSnapshots();
        Assert.Equal([first.Id, second.Id], listed.Select(e => e.Id));
        var loaded = vault.GetSnapshot(second.Id);
        Assert.Equal(first.Id, loaded.Parent);
        Assert.Equal(["safety"], loaded.Tags);
        Assert.Equal("hollow-knight", loaded.Meta["game"]);
        Assert.Equal("test-host", loaded.Host);
    }

    [Fact]
    public async Task Diff_lists_added_modified_and_removed_files()
    {
        using var temp = new TempDir();
        var live = temp.Sub("live");
        FileTree.Write(live, new Dictionary<string, byte[]> { ["a"] = [1], ["b"] = [2], ["c"] = [3] });
        using var vault = Vault.Create(temp.Sub("vault"), Data.Options());
        var before = await vault.BackupAsync(new BackupRequest([new BackupSource("s", live)]), None);
        File.WriteAllBytes(Path.Combine(live, "b"), [2, 2]);
        File.Delete(Path.Combine(live, "c"));
        File.WriteAllBytes(Path.Combine(live, "d"), [4]);
        var after = await vault.BackupAsync(new BackupRequest([new BackupSource("s", live)]), None);

        var diff = SnapshotDiff.Compute(before.Snapshot, after.Snapshot);

        Assert.Equal(["b:Modified", "c:Removed", "d:Added"], diff.Changes.Select(c => $"{c.Path}:{c.Kind}"));
        Assert.Equal(1, diff.SizeDelta);
    }

    [Fact]
    public async Task Prefixes_resolve_to_snapshot_ids()
    {
        using var temp = new TempDir();
        var live = temp.Sub("live");
        FileTree.Write(live, new Dictionary<string, byte[]> { ["a"] = [1] });
        using var vault = Vault.Create(temp.Sub("vault"), Data.Options());
        var backup = await vault.BackupAsync(new BackupRequest([new BackupSource("s", live)]), None);

        Assert.Equal(backup.Id, vault.ResolveSnapshotId(backup.Id.ToString()[..8]));
        Assert.Throws<VaultException>(() => vault.ResolveSnapshotId("ab"));
    }

    [Fact]
    public void A_vault_needs_an_empty_folder_and_has_one_writer()
    {
        using var temp = new TempDir();
        File.WriteAllText(Path.Combine(temp.Sub("busy"), "x"), "x");
        Assert.Throws<VaultException>(() => Vault.Create(temp.Sub("busy"), Data.Options()));

        using var vault = Vault.Create(temp.Sub("vault"), Data.Options());
        Assert.Throws<VaultLockedException>(() =>
            Vault.Open(temp.Sub("vault"), Data.Options() with { LockTimeout = TimeSpan.FromMilliseconds(200) }));
    }

    [Fact]
    public void Opening_a_folder_that_is_not_a_vault_fails_clearly()
    {
        using var temp = new TempDir();
        var ex = Assert.Throws<VaultException>(() => Vault.Open(temp.Path, Data.Options()));
        Assert.Contains("not a SaveVault vault", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_vault_of_a_newer_format_is_refused()
    {
        using var temp = new TempDir();
        using (Vault.Create(temp.Sub("vault"), Data.Options()))
        {
        }

        var config = Path.Combine(temp.Sub("vault"), "config");
        File.WriteAllText(config, File.ReadAllText(config).Replace("\"format\":1", "\"format\":2", StringComparison.Ordinal));
        var ex = Assert.Throws<VaultException>(() => Vault.Open(temp.Sub("vault"), Data.Options()));
        Assert.Contains("format 2", ex.Message, StringComparison.Ordinal);
    }
}

internal sealed class ManualClock(DateTimeOffset now) : TimeProvider
{
    private DateTimeOffset _now = now;

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;
}
