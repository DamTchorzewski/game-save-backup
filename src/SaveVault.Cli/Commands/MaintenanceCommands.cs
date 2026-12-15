using System.CommandLine;

using SaveVault.Storage;

namespace SaveVault.Cli;

internal static class MaintenanceCommands
{
    public static Command BuildForget(CliContext context)
    {
        var ids = new Argument<string[]>("snapshots") { Description = "Snapshot ids or prefixes.", Arity = ArgumentArity.OneOrMore };
        var command = new Command("forget", "Delete snapshots. Their data is freed by `prune`.") { ids };
        command.SetAction((result, _) => context.Guard(async () =>
        {
            using var vault = context.OpenVault(result);
            var resolved = result.GetValue(ids)!.Select(vault.ResolveSnapshotId).ToList();
            var removed = vault.Forget(resolved);
            await context.Output.WriteLineAsync($"Forgot {removed} snapshot(s). Run `prune` to free the space.")
                .ConfigureAwait(false);
            return CliApp.Ok;
        }));
        return command;
    }

    public static Command BuildPrune(CliContext context)
    {
        var command = new Command("prune", "Remove data that no snapshot uses.");
        command.SetAction((result, token) => context.Guard(async () =>
        {
            using var vault = context.OpenVault(result);
            var pruned = await vault.PruneAsync(cancellationToken: token).ConfigureAwait(false);
            await context.Output.WriteLineAsync(
                $"Freed {CliContext.Size(pruned.BytesFreed)}: {pruned.PacksDeleted} packs deleted, "
                + $"{pruned.PacksRewritten} rewritten, {pruned.OrphanPacksDeleted} orphans removed.").ConfigureAwait(false);
            return CliApp.Ok;
        }));
        return command;
    }

    public static Command BuildCheck(CliContext context)
    {
        var readData = new Option<bool>("--read-data") { Description = "Also read every pack and verify every chunk." };
        var command = new Command("check", "Verify the vault's structure (and data).") { readData };
        command.SetAction((result, token) => context.Guard(async () =>
        {
            using var vault = context.OpenVault(result);
            var report = await vault.CheckAsync(result.GetValue(readData), token).ConfigureAwait(false);
            foreach (var warning in report.Warnings)
            {
                await context.Output.WriteLineAsync($"warning: {warning}").ConfigureAwait(false);
            }

            foreach (var error in report.Errors)
            {
                await context.Output.WriteLineAsync($"error: {error}").ConfigureAwait(false);
            }

            await context.Output.WriteLineAsync(
                $"{(report.IsHealthy ? "OK" : "PROBLEMS FOUND")}: {report.Snapshots} snapshots, {report.Packs} packs, "
                + $"{report.Chunks} chunks.").ConfigureAwait(false);
            return report.IsHealthy ? CliApp.Ok : CliApp.Unhealthy;
        }));
        return command;
    }
}
