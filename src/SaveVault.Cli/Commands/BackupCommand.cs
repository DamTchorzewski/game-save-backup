using System.CommandLine;

using SaveVault.Storage;

namespace SaveVault.Cli;

internal static class BackupCommand
{
    public static Command Build(CliContext context)
    {
        var sources = new Option<string[]>("--source", "-s")
        {
            Description = "A folder to back up, as name=folder. Repeat for several folders.",
            Required = true,
        };
        var tags = new Option<string[]>("--tag", "-t") { Description = "A tag for the snapshot. Repeatable." };
        var parent = new Option<string?>("--parent") { Description = "The snapshot this one follows (id or prefix)." };
        var skip = new Option<bool>("--skip-unchanged")
        {
            Description = "Write nothing when the files equal the --parent snapshot.",
        };

        var command = new Command("backup", "Back up folders into a new snapshot.") { sources, tags, parent, skip };
        command.SetAction((result, token) => context.Guard(async () =>
        {
            using var vault = context.OpenVault(result);
            var request = new BackupRequest(
                [.. CliContext.ParsePairs(result.GetValue(sources), "Source").Select(p => new BackupSource(p.Name, p.Directory))])
            {
                Tags = result.GetValue(tags) ?? [],
                Parent = result.GetValue(parent) is { } p ? vault.ResolveSnapshotId(p) : null,
                SkipIfUnchanged = result.GetValue(skip),
            };

            var backup = await vault.BackupAsync(request, token).ConfigureAwait(false);
            foreach (var warning in backup.Snapshot.Warnings)
            {
                await context.Error.WriteLineAsync($"warning: {warning}").ConfigureAwait(false);
            }

            if (backup.Unchanged)
            {
                await context.Output.WriteLineAsync($"Unchanged since {backup.Id.ToShortString()}; nothing written.")
                    .ConfigureAwait(false);
                return CliApp.Ok;
            }

            var s = backup.Stats;
            await context.Output.WriteLineAsync(
                $"Snapshot {backup.Id.ToShortString()}: {s.Files} files, {CliContext.Size(s.BytesRead)} read, "
                + $"{s.NewChunks}/{s.Chunks} new chunks, {CliContext.Size(s.NewBytesStored)} stored").ConfigureAwait(false);
            return CliApp.Ok;
        }));
        return command;
    }
}
