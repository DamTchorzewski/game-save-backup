namespace SaveVault.Storage.Tests;

/// <summary>
/// "Never lose a save": the process is stopped at every write point of a backup, a restore and a prune (the fault
/// injector throws there, leaving the disk as a crash would). After reopening, the vault and the user's files must be
/// in a consistent state: the earlier snapshots restore exactly, and the live save is either untouched or fully
/// restored, never a mix.
/// </summary>
public sealed class CrashTests
{
    private static readonly Dictionary<string, byte[]> Before = new()
    {
        ["slot1.sav"] = Data.SaveLike(30_000, 1),
        ["slot2.sav"] = Data.Random(9000, 2),
        ["profile/settings.cfg"] = "difficulty=hard"u8.ToArray(),
    };

    private static readonly Dictionary<string, byte[]> After = new()
    {
        ["slot1.sav"] = Data.SaveLike(31_000, 3),
        ["slot2.sav"] = Data.Random(9000, 2),
        ["slot3.sav"] = Data.Random(12_000, 4),
    };

    public static TheoryData<string> BackupPoints => Points(RunBackup);

    public static TheoryData<string> RestorePoints => Points(RunRestore);

    public static TheoryData<string> PrunePoints => Points(RunPrune);

    [Theory]
    [MemberData(nameof(BackupPoints))]
    public async Task A_crash_during_a_backup_keeps_every_earlier_snapshot(string point)
    {
        using var temp = new TempDir();
        var crashed = await Assert.ThrowsAsync<SimulatedCrashException>(() => RunBackup(temp, CrashAt(point)));
        Assert.Contains(point, crashed.Message, StringComparison.Ordinal);

        using var vault = Vault.Open(temp.Sub("vault"), Data.Options());
        var report = await vault.CheckAsync(readData: true);
        Assert.True(report.IsHealthy, string.Join("; ", report.Errors));
        var first = vault.ListSnapshots()[0];
        await vault.RestoreAsync(first.Id, [new RestoreTarget("s", temp.Sub("check"))]);
        FileTree.AssertEqual(Before, FileTree.Read(temp.Sub("check")));

        // The vault keeps working, and a prune cleans whatever the crash left.
        var again = await vault.BackupAsync(new BackupRequest([new BackupSource("s", temp.Sub("live"))]));
        await vault.RestoreAsync(again.Id, [new RestoreTarget("s", temp.Sub("check2"))]);
        FileTree.AssertEqual(After, FileTree.Read(temp.Sub("check2")));
        await vault.PruneAsync();
        var clean = await vault.CheckAsync(readData: true);
        Assert.True(clean.IsHealthy && clean.Warnings.Count == 0, string.Join("; ", clean.Warnings));
    }

    [Theory]
    [MemberData(nameof(RestorePoints))]
    public async Task A_crash_during_a_restore_leaves_the_live_save_whole(string point)
    {
        using var temp = new TempDir();
        await Assert.ThrowsAsync<SimulatedCrashException>(() => RunRestore(temp, CrashAt(point)));

        using (var vault = Vault.Open(temp.Sub("vault"), Data.Options()))
        {
            // Before the journal exists there is nothing to recover, and nothing was touched.
            Assert.InRange(vault.RecoveredTransactions, 0, 1);
        }

        var live = FileTree.Read(temp.Sub("live"));
        var committed = point.StartsWith("journal:committed:renamed", StringComparison.Ordinal);
        // Before the commit point the restore is rolled back to the files as they were; after it, it is finished.
        FileTree.AssertEqual(committed ? Before : After, live);
        Assert.Empty(Directory.EnumerateFiles(temp.Sub("vault"), "*.json", SearchOption.AllDirectories));
    }

    [Theory]
    [MemberData(nameof(PrunePoints))]
    public async Task A_crash_during_a_prune_keeps_every_remaining_snapshot(string point)
    {
        using var temp = new TempDir();
        await Assert.ThrowsAsync<SimulatedCrashException>(() => RunPrune(temp, CrashAt(point)));

        using var vault = Vault.Open(temp.Sub("vault"), Data.Options());
        var report = await vault.CheckAsync(readData: true);
        Assert.True(report.IsHealthy, string.Join("; ", report.Errors));
        var remaining = Assert.Single(vault.ListSnapshots());
        await vault.RestoreAsync(remaining.Id, [new RestoreTarget("s", temp.Sub("check"))]);
        FileTree.AssertEqual(After, FileTree.Read(temp.Sub("check")));
        await vault.PruneAsync(new PruneOptions { RepackThreshold = 0 });
        var after = await vault.CheckAsync(readData: true);
        Assert.True(after.IsHealthy, string.Join("; ", after.Errors));
    }

    [Fact]
    public void Every_kind_of_operation_has_crash_points()
    {
        Assert.True(BackupPoints.Count >= 6);
        Assert.True(RestorePoints.Count >= 8);
        Assert.True(PrunePoints.Count >= 6);
    }

    // Snapshot of Before, then a backup of After.
    private static async Task RunBackup(TempDir temp, FaultInjector faults)
    {
        FileTree.Replace(temp.Sub("live"), Before);
        using (var vault = Vault.Create(temp.Sub("vault"), Data.Options()))
        {
            await vault.BackupAsync(new BackupRequest([new BackupSource("s", temp.Sub("live"))]));
        }

        FileTree.Replace(temp.Sub("live"), After);
        using (var vault = Vault.Open(temp.Sub("vault"), Data.Options(faults)))
        {
            await vault.BackupAsync(new BackupRequest([new BackupSource("s", temp.Sub("live"))]));
        }
    }

    // Snapshot of Before; the live folder then holds After and the snapshot is restored over it.
    private static async Task RunRestore(TempDir temp, FaultInjector faults)
    {
        FileTree.Replace(temp.Sub("live"), Before);
        ContentId id;
        using (var vault = Vault.Create(temp.Sub("vault"), Data.Options()))
        {
            id = (await vault.BackupAsync(new BackupRequest([new BackupSource("s", temp.Sub("live"))]))).Id;
        }

        FileTree.Replace(temp.Sub("live"), After);
        using (var vault = Vault.Open(temp.Sub("vault"), Data.Options(faults)))
        {
            await vault.RestoreAsync(id, [new RestoreTarget("s", temp.Sub("live"), [.. After.Keys])]);
        }
    }

    // Snapshots of Before and After; Before is forgotten and pruned with repacking.
    private static async Task RunPrune(TempDir temp, FaultInjector faults)
    {
        ContentId first;
        using (var vault = Vault.Create(temp.Sub("vault"), Data.Options()))
        {
            FileTree.Replace(temp.Sub("live"), Before);
            first = (await vault.BackupAsync(new BackupRequest([new BackupSource("s", temp.Sub("live"))]))).Id;
            FileTree.Replace(temp.Sub("live"), After);
            await vault.BackupAsync(new BackupRequest([new BackupSource("s", temp.Sub("live"))]));
            vault.Forget([first]);
        }

        using (var vault = Vault.Open(temp.Sub("vault"), Data.Options(faults)))
        {
            await vault.PruneAsync(new PruneOptions { RepackThreshold = 0 });
        }
    }

    private static FaultInjector CrashAt(string point)
    {
        var seen = new Dictionary<string, int>();
        return new FaultInjector
        {
            OnPoint = p =>
            {
                // Points recorded as "name#n" crash at the n-th time the name is passed.
                seen[p] = seen.GetValueOrDefault(p) + 1;
                if ($"{p}#{seen[p]}" == point)
                {
                    throw new SimulatedCrashException(point);
                }
            },
        };
    }

    /// <summary>Every point the scenario passes, in order, numbered per name.</summary>
    private static TheoryData<string> Points(Func<TempDir, FaultInjector, Task> scenario)
    {
        var points = new List<string>();
        var counts = new Dictionary<string, int>();
        using var temp = new TempDir();
        scenario(temp, new FaultInjector
        {
            OnPoint = p =>
            {
                counts[p] = counts.GetValueOrDefault(p) + 1;
                points.Add($"{p}#{counts[p]}");
            },
        }).GetAwaiter().GetResult();
        return [.. points];
    }
}
