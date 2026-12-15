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
        };
        var games = new Option<string[]>("--game", "-g")
        {
            Description = "A detected game to back up, by title (as the app does: guard, profile, retention). Repeatable.",
        };
        var tags = new Option<string[]>("--tag", "-t") { Description = "A tag for the snapshot. Repeatable." };
        var parent = new Option<string?>("--parent") { Description = "The snapshot this one follows (id or prefix)." };
        var skip = new Option<bool>("--skip-unchanged")
        {
            Description = "Write nothing when the files equal the --parent snapshot.",
        };

        var command = new Command("backup", "Back up detected games (--game) or folders (--source) into a new snapshot.")
        {
            games,
            sources,
            tags,
            parent,
            skip,
        };
        command.Validators.Add(result =>
        {
            var byGame = result.GetValue(games) is { Length: > 0 };
            var byFolder = result.GetValue(sources) is { Length: > 0 };
            if (byGame == byFolder)
            {
                result.AddError("Give --game or --source (not both).");
            }
            else if (byGame && (result.GetValue(tags) is { Length: > 0 } || result.GetValue(parent) is not null))
            {
                result.AddError("--tag and --parent go with --source; game snapshots are tagged by the app.");
            }
        });
        command.SetAction((result, token) => context.Guard(async () =>
        {
            if (result.GetValue(games) is { Length: > 0 } titles)
            {
                return await GameCommands.BackupGamesAsync(context, result, titles, token).ConfigureAwait(false);
            }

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
