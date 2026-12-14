namespace SaveVault.Storage.Tests;

public sealed class PruneTests
{
    [Fact]
    public async Task Forgetting_and_pruning_frees_the_space_of_unique_chunks()
    {
        using var temp = new TempDir();
        var live = temp.Sub("live");
        using var vault = Vault.Create(temp.Sub("vault"), Data.Options());
        FileTree.Replace(live, new Dictionary<string, byte[]> { ["a.sav"] = Data.Random(300_000, 1) });
        var old = await vault.BackupAsync(new BackupRequest([new BackupSource("s", live)]));
        FileTree.Replace(live, new Dictionary<string, byte[]> { ["a.sav"] = Data.Random(300_000, 2) });
        var current = await vault.BackupAsync(new BackupRequest([new BackupSource("s", live)]));
        var before = vault.GetStats();

        Assert.Equal(1, vault.Forget([old.Id]));
        var result = await vault.PruneAsync();

        Assert.True(result.BytesFreed >= 290_000, $"freed {result.BytesFreed}");
        Assert.True(vault.GetStats().PackBytes < before.PackBytes);
        await vault.RestoreAsync(current.Id, [new RestoreTarget("s", temp.Sub("out"))]);
        FileTree.AssertEqual(FileTree.Read(live), FileTree.Read(temp.Sub("out")));
    }

    [Fact]
    public async Task Prune_without_garbage_changes_nothing()
    {
        using var temp = new TempDir();
        FileTree.Write(temp.Sub("live"), new Dictionary<string, byte[]> { ["a"] = Data.Random(1000, 1) });
        using var vault = Vault.Create(temp.Sub("vault"), Data.Options());
        await vault.BackupAsync(new BackupRequest([new BackupSource("s", temp.Sub("live"))]));

        Assert.Equal(new PruneResult(0, 0, 0, 0), await vault.PruneAsync());
    }

    [Fact]
    public async Task Hundred_versions_of_a_slowly_changing_save_cost_little_more_than_one()
    {
        using var temp = new TempDir();
        var live = temp.Sub("live");
        var save = Data.SaveLike(2_000_000, 42);
        var random = new Random(42);
        using var vault = Vault.Create(temp.Sub("vault"), Data.Options(chunker: Chunking.ChunkerOptions.Default));
        long stored = 0;
        for (var version = 0; version < 100; version++)
        {
            // A session changes a few small regions of the save (inventory, position, play time).
            for (var edit = 0; edit < 3; edit++)
            {
                var at = random.Next(save.Length - 64);
                random.NextBytes(save.AsSpan(at, 32));
            }

            FileTree.Replace(live, new Dictionary<string, byte[]> { ["campaign.sav"] = save });
            stored = (await vault.BackupAsync(new BackupRequest([new BackupSource("s", live)]))).Stats.NewBytesStored;
        }

        var stats = vault.GetStats();
        var one = save.Length;
        Assert.True(stats.PackBytes < one * 12L, $"100 versions take {stats.PackBytes} bytes; one is {one}");
        Assert.True(stored < one / 5, $"the last version added {stored} bytes");
    }
}
