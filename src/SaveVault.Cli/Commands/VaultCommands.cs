using System.CommandLine;
using System.Globalization;

using SaveVault.Storage;

namespace SaveVault.Cli;

internal static class VaultCommands
{
    public static Command Build(CliContext context)
    {
        var vault = new Command("vault", "Create, inspect and repair a vault.");

        var init = new Command("init", "Create an empty vault in the --vault folder.");
        init.SetAction((result, _) => context.Guard(async () =>
        {
            using var created = Vault.Create(context.VaultPath(result));
            await context.Output.WriteLineAsync($"Created vault {created.Config.Id} in {created.Location}").ConfigureAwait(false);
            return CliApp.Ok;
        }));

        var stats = new Command("stats", "Show the size of the vault and how much deduplication saves.");
        stats.SetAction((result, _) => context.Guard(async () =>
        {
            using var opened = context.OpenVault(result);
            var s = opened.GetStats();
            var logical = opened.ListSnapshots().Sum(e => e.Snapshot.TotalSize);
            var ratio = s.PackBytes == 0 ? 0 : (double)logical / s.PackBytes;
            await context.Output.WriteLineAsync(string.Create(CultureInfo.InvariantCulture, $"""
                Vault       {opened.Location}
                Snapshots   {s.Snapshots}
                Files total {CliContext.Size(logical)} (all snapshots, as restored)
                Stored      {CliContext.Size(s.PackBytes)} in {s.Packs} packs, {s.Chunks} unique chunks
                Ratio       {ratio:0.0}x
                """)).ConfigureAwait(false);
            return CliApp.Ok;
        }));

        var repair = new Command("repair", "Rebuild the index from the packs (after a damaged or lost index file).");
        repair.SetAction((result, _) => context.Guard(async () =>
        {
            // Opening fails on a damaged index, so the index files are moved aside first.
            var path = context.VaultPath(result);
            var indexDirectory = Path.Combine(path, "index");
            var aside = Path.Combine(path, "index.damaged-" + DateTime.UtcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture));
            if (Directory.Exists(indexDirectory))
            {
                Directory.Move(indexDirectory, aside);
            }

            using var opened = context.OpenVault(result);
            var problems = opened.RepairIndex();
            foreach (var problem in problems)
            {
                await context.Error.WriteLineAsync($"warning: {problem}").ConfigureAwait(false);
            }

            Directory.Delete(aside, recursive: true);
            await context.Output.WriteLineAsync($"Index rebuilt: {opened.GetStats().Packs} packs.").ConfigureAwait(false);
            return problems.Count == 0 ? CliApp.Ok : CliApp.Unhealthy;
        }));

        vault.Subcommands.Add(init);
        vault.Subcommands.Add(stats);
        vault.Subcommands.Add(repair);
        return vault;
    }
}
