using System.CommandLine;

using SaveVault.Storage.Snapshots;

namespace SaveVault.Cli;

internal static class SnapshotCommands
{
    public static Command BuildList(CliContext context)
    {
        var tag = new Option<string?>("--tag") { Description = "Only snapshots with this tag." };
        var command = new Command("snapshots", "List the snapshots, oldest first.") { tag };
        command.SetAction((result, _) => context.Guard(async () =>
        {
            using var vault = context.OpenVault(result);
            var filter = result.GetValue(tag);
            foreach (var entry in vault.ListSnapshots().Where(e => filter is null || e.Snapshot.Tags.Contains(filter)))
            {
                await context.Output.WriteLineAsync(CliContext.Describe(entry)).ConfigureAwait(false);
            }

            return 0;
        }));
        return command;
    }

    public static Command BuildShow(CliContext context)
    {
        var id = new Argument<string>("snapshot") { Description = "Snapshot id or a unique prefix of it." };
        var command = new Command("show", "List the files of a snapshot.") { id };
        command.SetAction((result, _) => context.Guard(async () =>
        {
            using var vault = context.OpenVault(result);
            var snapshotId = vault.ResolveSnapshotId(result.GetValue(id)!);
            var snapshot = vault.GetSnapshot(snapshotId);
            await context.Output.WriteLineAsync(CliContext.Describe(new SnapshotEntry(snapshotId, snapshot)))
                .ConfigureAwait(false);
            foreach (var (key, value) in snapshot.Meta)
            {
                await context.Output.WriteLineAsync($"  {key}: {value}").ConfigureAwait(false);
            }

            foreach (var root in snapshot.Roots)
            {
                await context.Output.WriteLineAsync($"[{root.Name}]").ConfigureAwait(false);
                foreach (var file in root.Files)
                {
                    await context.Output.WriteLineAsync($"  {CliContext.Size(file.Size),10}  {file.Path}").ConfigureAwait(false);
                }
            }

            foreach (var warning in snapshot.Warnings)
            {
                await context.Output.WriteLineAsync($"warning: {warning}").ConfigureAwait(false);
            }

            return 0;
        }));
        return command;
    }

    public static Command BuildDiff(CliContext context)
    {
        var from = new Argument<string>("from") { Description = "The older snapshot." };
        var to = new Argument<string>("to") { Description = "The newer snapshot." };
        var command = new Command("diff", "Show the files added, changed and removed between two snapshots.") { from, to };
        command.SetAction((result, _) => context.Guard(async () =>
        {
            using var vault = context.OpenVault(result);
            var older = vault.GetSnapshot(vault.ResolveSnapshotId(result.GetValue(from)!));
            var newer = vault.GetSnapshot(vault.ResolveSnapshotId(result.GetValue(to)!));
            var diff = SnapshotDiff.Compute(older, newer);
            foreach (var change in diff.Changes)
            {
                var mark = change.Kind switch { ChangeKind.Added => "+", ChangeKind.Removed => "-", _ => "~" };
                await context.Output.WriteLineAsync(
                    $"{mark} {change.Root}/{change.Path}  {CliContext.Size(change.OldSize)} -> {CliContext.Size(change.NewSize)}")
                    .ConfigureAwait(false);
            }

            await context.Output.WriteLineAsync(
                $"{diff.Added.Count()} added, {diff.Modified.Count()} changed, {diff.Removed.Count()} removed, "
                + $"size {(diff.SizeDelta >= 0 ? "+" : "")}{CliContext.Size(diff.SizeDelta)}").ConfigureAwait(false);
            return 0;
        }));
        return command;
    }
}
