using System.Text;

namespace SaveVault.Storage.Tests;

/// <summary>Damage on disk or in transit is detected, reported and never written into a live save.</summary>
public sealed class CorruptionTests
{
    [Fact]
    public async Task A_flipped_byte_in_a_pack_is_detected_and_nothing_is_restored()
    {
        using var temp = new TempDir();
        FileTree.Write(temp.Sub("live"), new Dictionary<string, byte[]> { ["a.sav"] = Data.Random(20_000, 1) });
        using var vault = Vault.Create(temp.Sub("vault"), Data.Options());
        var backup = await vault.BackupAsync(new BackupRequest([new BackupSource("s", temp.Sub("live"))]));
        var pack = Directory.EnumerateFiles(Path.Combine(temp.Sub("vault"), "packs"), "*", SearchOption.AllDirectories)
            .Single();
        var bytes = File.ReadAllBytes(pack);
        bytes[100] ^= 0x01;
        File.WriteAllBytes(pack, bytes);

        var report = await vault.CheckAsync(readData: true);
        Assert.False(report.IsHealthy);
        await Assert.ThrowsAsync<CorruptDataException>(() =>
            vault.RestoreAsync(backup.Id, [new RestoreTarget("s", temp.Sub("out"))]));
        Assert.Empty(FileTree.Read(temp.Sub("out")));
    }

    [Fact]
    public async Task A_tampered_snapshot_is_refused()
    {
        using var temp = new TempDir();
        FileTree.Write(temp.Sub("live"), new Dictionary<string, byte[]> { ["a.sav"] = [1, 2, 3] });
        using var vault = Vault.Create(temp.Sub("vault"), Data.Options());
        var backup = await vault.BackupAsync(new BackupRequest([new BackupSource("s", temp.Sub("live"))]));
        var path = Path.Combine(temp.Sub("vault"), "snapshots", backup.Id.ToString());
        File.AppendAllText(path, "x");

        Assert.Throws<CorruptDataException>(() => vault.GetSnapshot(backup.Id));
        Assert.Empty(vault.ListSnapshots());
        Assert.False((await vault.CheckAsync()).IsHealthy);
    }

    [Fact]
    public async Task A_lost_index_is_rebuilt_from_the_packs()
    {
        using var temp = new TempDir();
        var files = new Dictionary<string, byte[]> { ["a.sav"] = Data.Random(50_000, 1) };
        FileTree.Write(temp.Sub("live"), files);
        ContentId id;
        using (var vault = Vault.Create(temp.Sub("vault"), Data.Options()))
        {
            id = (await vault.BackupAsync(new BackupRequest([new BackupSource("s", temp.Sub("live"))]))).Id;
        }

        foreach (var index in Directory.EnumerateFiles(Path.Combine(temp.Sub("vault"), "index")))
        {
            File.Delete(index);
        }

        using (var vault = Vault.Open(temp.Sub("vault"), Data.Options()))
        {
            Assert.False((await vault.CheckAsync()).IsHealthy);
            Assert.Empty(vault.RepairIndex());
            Assert.True((await vault.CheckAsync(readData: true)).IsHealthy);
            await vault.RestoreAsync(id, [new RestoreTarget("s", temp.Sub("out"))]);
        }

        FileTree.AssertEqual(files, FileTree.Read(temp.Sub("out")));
    }

    [Theory]
    [InlineData("../escape.sav")]
    [InlineData("a/../../escape.sav")]
    [InlineData("/etc/passwd")]
    [InlineData("C:/Windows/win.ini")]
    [InlineData("")]
    [InlineData("a//b")]
    public void Paths_that_leave_the_target_folder_are_rejected(string path)
    {
        using var temp = new TempDir();
        Assert.Throws<VaultException>(() => SafePath.Resolve(temp.Path, path));
    }

    [Fact]
    public void A_damaged_index_file_stops_the_open_with_a_hint()
    {
        using var temp = new TempDir();
        using (var vault = Vault.Create(temp.Sub("vault"), Data.Options()))
        {
        }

        var bogus = Encoding.ASCII.GetBytes("SVINDX\0\u0001garbage");
        File.WriteAllBytes(Path.Combine(temp.Sub("vault"), "index", ContentId.Compute([9]).ToString()), bogus);
        var ex = Assert.Throws<CorruptDataException>(() => Vault.Open(temp.Sub("vault"), Data.Options()));
        Assert.Contains("repair", ex.Message, StringComparison.Ordinal);
    }
}
