using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;

namespace SaveVault.Storage.Tests;

/// <summary>
/// The core promise as properties: whatever the files, a restore gives back exactly what was backed up, and after
/// any sequence of backups, edits, forgets and prunes every remaining snapshot still restores exactly.
/// </summary>
public sealed class VaultPropertyTests
{
    [Property(MaxTest = 60)]
    public Property Restore_returns_exactly_what_was_backed_up() =>
        Prop.ForAll(Generators.TreeArb, files =>
        {
            using var temp = new TempDir();
            FileTree.Write(temp.Sub("live"), files);
            using var vault = Vault.Create(temp.Sub("vault"), Data.Options());
            var backup = vault.BackupAsync(new BackupRequest([new BackupSource("saves", temp.Sub("live"))]))
                .GetAwaiter().GetResult();
            vault.RestoreAsync(backup.Id, [new RestoreTarget("saves", temp.Sub("out"))]).GetAwaiter().GetResult();
            return FileTree.AreEqual(files, FileTree.Read(temp.Sub("out")));
        });

    [Property(MaxTest = 60)]
    public Property Restoring_over_other_files_gives_the_snapshot_exactly() =>
        Prop.ForAll(Generators.TreeArb, Generators.TreeArb, (saved, current) =>
        {
            using var temp = new TempDir();
            FileTree.Write(temp.Sub("live"), saved);
            using var vault = Vault.Create(temp.Sub("vault"), Data.Options());
            var backup = vault.BackupAsync(new BackupRequest([new BackupSource("saves", temp.Sub("live"))]))
                .GetAwaiter().GetResult();
            FileTree.Replace(temp.Sub("live"), current);
            vault.RestoreAsync(backup.Id, [new RestoreTarget("saves", temp.Sub("live"), [.. current.Keys])])
                .GetAwaiter().GetResult();
            return FileTree.AreEqual(saved, FileTree.Read(temp.Sub("live")));
        });

    [Property(MaxTest = 30)]
    public Property Every_remaining_snapshot_restores_after_any_history() =>
        Prop.ForAll(Arb.From(Gen.ListOf(Operation).Select(l => l.Take(14).ToList())), operations =>
        {
            using var temp = new TempDir();
            var live = temp.Sub("live");
            var expected = new Dictionary<ContentId, Dictionary<string, byte[]>>();
            using var vault = Vault.Create(temp.Sub("vault"), Data.Options());
            foreach (var op in operations)
            {
                switch (op)
                {
                    case Op.Write w:
                        FileTree.Replace(live, w.Files);
                        break;
                    case Op.Backup:
                        var backup = vault.BackupAsync(new BackupRequest([new BackupSource("s", live)]))
                            .GetAwaiter().GetResult();
                        expected[backup.Id] = FileTree.Read(live);
                        break;
                    case Op.Forget f when expected.Count > 0:
                        var victim = expected.Keys.Order().ElementAt(f.Index % expected.Count);
                        vault.Forget([victim]);
                        expected.Remove(victim);
                        break;
                    case Op.Prune p:
                        vault.PruneAsync(new PruneOptions { RepackThreshold = p.Threshold }).GetAwaiter().GetResult();
                        break;
                }
            }

            var report = vault.CheckAsync(readData: true).GetAwaiter().GetResult();
            if (!report.IsHealthy)
            {
                return false;
            }

            foreach (var (id, files) in expected)
            {
                var target = Path.Combine(temp.Path, "out-" + id.ToShortString());
                vault.RestoreAsync(id, [new RestoreTarget("s", target)]).GetAwaiter().GetResult();
                if (!FileTree.AreEqual(files, FileTree.Read(target)))
                {
                    return false;
                }
            }

            return true;
        });

    private static Gen<Op> Operation => Gen.Frequency(
        (4, Generators.Tree.Select(t => (Op)new Op.Write(t))),
        (4, Gen.Constant((Op)new Op.Backup())),
        (2, Gen.Choose(0, 100).Select(i => (Op)new Op.Forget(i))),
        (2, Gen.Elements(0.0, 0.25, 0.9).Select(t => (Op)new Op.Prune(t))));

    public abstract record Op
    {
        public sealed record Write(Dictionary<string, byte[]> Files) : Op;

        public sealed record Backup : Op;

        public sealed record Forget(int Index) : Op;

        public sealed record Prune(double Threshold) : Op;
    }
}
