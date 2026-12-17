using System.Text;

using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;

using SaveVault.Storage.Crypto;
using SaveVault.Storage.Sync;

namespace SaveVault.Storage.Tests;

/// <summary>Two machines and a folder standing in for the cloud.</summary>
public sealed class SyncTests
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly string[] Rounds = ["a", "b", "a", "b"];
    private static readonly Guid RemoteId = Guid.Parse("6f1c1f0e-34a2-4d5e-9a63-2a8f5e0c7b11");

    private sealed class World : IDisposable
    {
        private readonly TempDir _temp = new();

        public World()
        {
            Cloud = new FolderRemote(_temp.Sub("cloud"));
            Cipher = new FileCipher(Enumerable.Range(1, 32).Select(i => (byte)i).ToArray());
            using (Vault.Create(_temp.Sub("a-vault"), Data.Options()))
            {
            }

            using (Vault.Create(_temp.Sub("b-vault"), Data.Options()))
            {
            }
        }

        public FolderRemote Cloud { get; }

        public FileCipher Cipher { get; }

        public string Live(string machine) => _temp.Sub(machine + "-live");

        public Vault Open(string machine) => Vault.Open(Path.Combine(_temp.Path, machine + "-vault"), Data.Options());

        public async Task<ContentId> Backup(string machine, IReadOnlyDictionary<string, byte[]> files)
        {
            FileTree.Replace(Live(machine), files);
            using var vault = Open(machine);
            return (await vault.BackupAsync(new BackupRequest([new BackupSource("saves", Live(machine))]), None)).Id;
        }

        public async Task<SyncResult> Sync(string machine, SyncOptions? options = null)
        {
            using var vault = Open(machine);
            return await vault.SyncAsync(Cloud, Cipher, RemoteId, options, None);
        }

        public Dictionary<string, byte[]> Restore(string machine, ContentId id)
        {
            var target = _temp.Sub($"{machine}-out-{Guid.NewGuid():N}");
            using var vault = Open(machine);
            vault.RestoreAsync(id, [new RestoreTarget("saves", target)]).GetAwaiter().GetResult();
            return FileTree.Read(target);
        }

        public HashSet<ContentId> Snapshots(string machine)
        {
            using var vault = Open(machine);
            return [.. vault.ListSnapshots().Select(s => s.Id)];
        }

        public void Dispose()
        {
            Cipher.Dispose();
            _temp.Dispose();
        }
    }

    [Fact]
    public async Task A_backup_made_on_one_machine_restores_on_another()
    {
        using var world = new World();
        var files = new Dictionary<string, byte[]> { ["slot1.sav"] = Data.SaveLike(200_000, 3), ["options.ini"] = "fov=90"u8.ToArray() };
        var id = await world.Backup("a", files);

        var up = await world.Sync("a");
        var down = await world.Sync("b");

        Assert.True(up.Uploaded >= 3);
        Assert.Equal(up.Uploaded, down.Downloaded);
        FileTree.AssertEqual(files, world.Restore("b", id));
        var again = await world.Sync("a");
        Assert.Equal(new SyncResult(0, 0, 0, 0, 0, 0, 1) { SnapshotIds = again.SnapshotIds }, again);
        Assert.Equal([id.ToString()], again.SnapshotIds);
    }

    [Fact]
    public async Task The_cloud_sees_only_ciphertext()
    {
        using var world = new World();
        var marker = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("TIDEBREAKER-SAVE-MARKER ", 400)));
        await world.Backup("a", new Dictionary<string, byte[]> { ["marker.sav"] = marker });
        await world.Sync("a");

        foreach (var (path, bytes) in FileTree.Read(world.Cloud.Root))
        {
            Assert.DoesNotContain("TIDEBREAKER", Encoding.Latin1.GetString(bytes), StringComparison.Ordinal);
            Assert.DoesNotContain("marker.sav", Encoding.Latin1.GetString(bytes), StringComparison.Ordinal);
            Assert.StartsWith("SVCRYP", Encoding.Latin1.GetString(bytes), StringComparison.Ordinal);
            Assert.DoesNotContain("..", path, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Pruning_on_one_machine_is_carried_to_the_cloud_and_the_other_machine()
    {
        using var world = new World();
        var first = await world.Backup("a", new Dictionary<string, byte[]> { ["s.sav"] = Data.SaveLike(80_000, 1) });
        var second = await world.Backup("a", new Dictionary<string, byte[]> { ["s.sav"] = Data.SaveLike(80_000, 2) });
        await world.Sync("a");
        await world.Sync("b");

        using (var vault = world.Open("a"))
        {
            vault.Forget([first]);
            await vault.PruneAsync(cancellationToken: None);
        }

        var a = await world.Sync("a");
        var b = await world.Sync("b");

        Assert.True(a.DeletedRemote >= 1);
        Assert.Equal(1, b.ForgottenLocal);
        Assert.Equal([second], world.Snapshots("b"));
        FileTree.AssertEqual(new Dictionary<string, byte[]> { ["s.sav"] = Data.SaveLike(80_000, 2) }, world.Restore("b", second));
    }

    [Fact]
    public async Task A_cloud_that_lost_its_files_changes_nothing()
    {
        using var world = new World();
        for (var i = 0; i < 3; i++)
        {
            await world.Backup("a", new Dictionary<string, byte[]> { ["s.sav"] = Data.SaveLike(30_000, i) });
        }

        await world.Sync("a");
        Directory.Delete(world.Cloud.Root, recursive: true);

        var ex = await Assert.ThrowsAsync<VaultException>(() => world.Sync("a"));
        Assert.Contains("no longer holds", ex.Message, StringComparison.Ordinal);
        Assert.Equal(3, world.Snapshots("a").Count);
    }

    [Fact]
    public async Task A_file_changed_in_the_cloud_is_refused_and_nothing_is_written()
    {
        using var world = new World();
        await world.Backup("a", new Dictionary<string, byte[]> { ["s.sav"] = Data.SaveLike(30_000, 9) });
        await world.Sync("a");
        var snapshot = Directory.EnumerateFiles(Path.Combine(world.Cloud.Root, "snapshots")).Single();
        var bytes = File.ReadAllBytes(snapshot);
        bytes[^20] ^= 1;
        File.WriteAllBytes(snapshot, bytes);

        await Assert.ThrowsAsync<CorruptDataException>(() => world.Sync("b"));
        Assert.Empty(world.Snapshots("b"));
    }

    [Fact]
    public async Task Merged_files_get_the_lines_of_both_machines()
    {
        using var world = new World();
        var options = new SyncOptions { MergedFiles = ["guard/accepted"] };
        Assert.Equal(0, (await world.Sync("a", options)).Uploaded); // nothing to merge yet: nothing uploaded
        Write("a", "guard/accepted", "aaa\n");
        Write("b", "guard/accepted", "bbb\n");

        await world.Sync("a", options);
        await world.Sync("b", options);
        await world.Sync("a", options);

        Assert.Equal("aaa\nbbb\n", Read("a", "guard/accepted"));
        Assert.Equal("aaa\nbbb\n", Read("b", "guard/accepted"));

        void Write(string machine, string path, string text)
        {
            using var vault = world.Open(machine);
            var full = Path.Combine(vault.Location, path);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, text);
        }

        string Read(string machine, string path)
        {
            using var vault = world.Open(machine);
            return File.ReadAllText(Path.Combine(vault.Location, path));
        }
    }

    /// <summary>
    /// Whatever two machines do in whatever order (back up, sync, forget and prune), after both sync twice they hold
    /// the same snapshots, and every snapshot restores exactly on both.
    /// </summary>
    [Property(MaxTest = 25)]
    public Property Two_machines_converge_and_every_snapshot_restores() =>
        Prop.ForAll(Arb.From(Gen.ListOf(Step).Select(l => l.Take(12).ToList())), steps =>
        {
            using var world = new World();
            var expected = new Dictionary<ContentId, Dictionary<string, byte[]>>();
            foreach (var (machine, kind, seed) in steps)
            {
                switch (kind)
                {
                    case 0:
                        var files = new Dictionary<string, byte[]>
                        {
                            ["slot.sav"] = Data.SaveLike(20_000 + (seed % 5 * 7_000), seed),
                            [$"extra{seed % 3}.dat"] = Data.SaveLike(3_000, seed + 100),
                        };
                        expected[world.Backup(machine, files).GetAwaiter().GetResult()] = files;
                        break;
                    case 1:
                        world.Sync(machine).GetAwaiter().GetResult();
                        break;
                    default:
                        using (var vault = world.Open(machine))
                        {
                            var oldest = vault.ListSnapshots().OrderBy(s => s.Snapshot.Time).FirstOrDefault();
                            if (oldest is not null)
                            {
                                vault.Forget([oldest.Id]);
                                vault.PruneAsync().GetAwaiter().GetResult();
                            }
                        }

                        break;
                }
            }

            foreach (var machine in Rounds)
            {
                world.Sync(machine).GetAwaiter().GetResult();
            }

            var a = world.Snapshots("a");
            var b = world.Snapshots("b");
            return (a.SetEquals(b)
                    && a.All(id => FileTree.AreEqual(expected[id], world.Restore("a", id))
                                   && FileTree.AreEqual(expected[id], world.Restore("b", id))))
                .Label($"a={a.Count} b={b.Count}");
        });

    private static Gen<(string Machine, int Kind, int Seed)> Step =>
        from machine in Gen.Elements("a", "b")
        from kind in Gen.Frequency((5, Gen.Constant(0)), (4, Gen.Constant(1)), (1, Gen.Constant(2)))
        from seed in Gen.Choose(0, 40)
        select (machine, kind, seed);
}
