using System.CommandLine;
using System.Globalization;

using SaveVault.Application.Games;
using SaveVault.Application.Saves;
using SaveVault.Domain.Games;
using SaveVault.Infrastructure.Saves;
using SaveVault.Storage;

namespace SaveVault.Cli;

/// <summary>Commands on detected games: backups by title, profiles and their retention, Xbox containers.</summary>
internal static class GameCommands
{
    /// <summary>Backs up detected games by title, the way the app does: the guard, profiles and retention apply.</summary>
    public static async Task<int> BackupGamesAsync(CliContext context, ParseResult result, IReadOnlyList<string> titles,
        CancellationToken token)
    {
        var store = Store(context, result);
        var failed = 0;
        foreach (var title in titles)
        {
            var game = await context.FindGameAsync(title, token).ConfigureAwait(false);
            try
            {
                var backup = await store.BackupAsync(game, SnapshotReason.Manual, token).ConfigureAwait(false);
                var snapshot = backup.Snapshot;
                await context.Output.WriteLineAsync(backup.Unchanged
                    ? $"{game.Title}: unchanged since {snapshot.ShortId}; nothing written."
                    : string.Create(CultureInfo.InvariantCulture,
                        $"{game.Title}: snapshot {snapshot.ShortId} ({snapshot.Profile}), {snapshot.Files} files, {CliContext.Size(snapshot.Size)}, {CliContext.Size(backup.NewBytesStored)} new"))
                    .ConfigureAwait(false);
                foreach (var finding in snapshot.GuardFindings)
                {
                    await context.Error.WriteLineAsync($"guard: {finding.File ?? game.Title} {finding.Message}")
                        .ConfigureAwait(false);
                }
            }
            catch (VaultException ex)
            {
                await context.Error.WriteLineAsync($"error: {ex.Message}").ConfigureAwait(false);
                failed++;
            }
        }

        return failed == 0 ? CliApp.Ok : CliApp.Error;
    }

    public static Command BuildProfiles(CliContext context)
    {
        var game = new Argument<string>("game") { Description = "The game's title, or a unique part of it." };
        var list = new Command("profiles", "List a game's profiles; the active one is marked with *.") { game };
        list.SetAction((result, token) => context.Guard(async () =>
        {
            var key = await context.GameKeyAsync(result.GetValue(game)!, token).ConfigureAwait(false);
            var store = Store(context, result);
            foreach (var profile in await store.ProfilesAsync(key, token).ConfigureAwait(false))
            {
                var retention = await store.RetentionAsync(key, profile.Name, token).ConfigureAwait(false);
                await context.Output.WriteLineAsync(string.Create(CultureInfo.InvariantCulture,
                    $"{(profile.IsActive ? '*' : ' ')} {profile.Name,-24} {profile.Snapshots,4} snapshots  {(profile.Latest is { } t ? CliContext.Time(t) : "-"),19}  {Describe(retention)}"))
                    .ConfigureAwait(false);
            }

            return CliApp.Ok;
        }));

        list.Subcommands.Add(Create(context));
        list.Subcommands.Add(Switch(context));
        list.Subcommands.Add(Rename(context));
        list.Subcommands.Add(Delete(context));
        list.Subcommands.Add(Retention(context));
        return list;
    }

    public static Command BuildXbox(CliContext context)
    {
        var folder = new Argument<string>("folder")
        {
            Description = "A game's wgs folder: %LOCALAPPDATA%/Packages/<package>/SystemAppData/wgs.",
        };
        var list = new Command("list", "List the files in the Xbox app's save containers under their own names.") { folder };
        list.SetAction((result, _) => context.Guard(async () =>
        {
            var root = result.GetValue(folder)!;
            var files = XboxContainers.Read(root);
            foreach (var file in files)
            {
                var size = new FileInfo(Path.Combine(root, file.BlobPath)) is { Exists: true } info ? info.Length : 0;
                await context.Output.WriteLineAsync($"{file.ReadablePath,-50} {CliContext.Size(size),10}  {file.BlobPath}")
                    .ConfigureAwait(false);
            }

            await context.Output.WriteLineAsync($"{files.Count} files").ConfigureAwait(false);
            return CliApp.Ok;
        }));

        var export = new Command("export", "Copy the files out of the containers under their own names.")
        {
            folder,
        };
        var target = new Argument<string>("target") { Description = "The folder to copy them into." };
        export.Arguments.Add(target);
        export.SetAction((result, _) => context.Guard(async () =>
        {
            var count = XboxContainers.Extract(result.GetValue(folder)!, result.GetValue(target)!);
            await context.Output.WriteLineAsync($"{count} files copied to {result.GetValue(target)}").ConfigureAwait(false);
            return CliApp.Ok;
        }));

        return new Command("xbox", "Open the save containers of the Xbox app / Game Pass.") { list, export };
    }

    private static Command Create(CliContext context)
    {
        var (game, name) = (GameArgument(), NameArgument("The new profile's name."));
        var command = new Command("create", "Start a new profile from the save on disk and make it active.") { game, name };
        command.SetAction((result, token) => context.Guard(async () =>
        {
            var detected = await context.FindGameAsync(result.GetValue(game)!, token).ConfigureAwait(false);
            var snapshot = await Store(context, result).CreateProfileAsync(detected, result.GetValue(name)!, token)
                .ConfigureAwait(false);
            await context.Output.WriteLineAsync($"{detected.Title}: profile {snapshot.Profile} created from {snapshot.ShortId} and active.")
                .ConfigureAwait(false);
            return CliApp.Ok;
        }));
        return command;
    }

    private static Command Switch(CliContext context)
    {
        var (game, name) = (GameArgument(), NameArgument("The profile to switch to."));
        var command = new Command("switch", "Keep the save on disk in its profile and put back the other profile's newest good snapshot.")
        {
            game,
            name,
        };
        command.SetAction((result, token) => context.Guard(async () =>
        {
            var detected = await context.FindGameAsync(result.GetValue(game)!, token).ConfigureAwait(false);
            var switched = await Store(context, result).SwitchProfileAsync(detected, result.GetValue(name)!, token)
                .ConfigureAwait(false);
            await context.Output.WriteLineAsync(
                    $"{detected.Title}: {switched.Restored.Profile} is live ({switched.Restored.ShortId})"
                    + (switched.Kept is { } kept ? $"; the previous save is kept in {kept.ShortId}." : "."))
                .ConfigureAwait(false);
            return CliApp.Ok;
        }));
        return command;
    }

    private static Command Rename(CliContext context)
    {
        var (game, name) = (GameArgument(), NameArgument("The profile to rename."));
        var newName = new Argument<string>("new-name") { Description = "Its new name." };
        var command = new Command("rename", "Rename a profile.") { game, name, newName };
        command.SetAction((result, token) => context.Guard(async () =>
        {
            var key = await context.GameKeyAsync(result.GetValue(game)!, token).ConfigureAwait(false);
            await Store(context, result).RenameProfileAsync(key, result.GetValue(name)!, result.GetValue(newName)!, token)
                .ConfigureAwait(false);
            await context.Output.WriteLineAsync($"Renamed {result.GetValue(name)} to {result.GetValue(newName)!.Trim()}.")
                .ConfigureAwait(false);
            return CliApp.Ok;
        }));
        return command;
    }

    private static Command Delete(CliContext context)
    {
        var (game, name) = (GameArgument(), NameArgument("The profile to delete."));
        var command = new Command("delete", "Forget every snapshot of a profile that is not active; `prune` frees the space.")
        {
            game,
            name,
        };
        command.SetAction((result, token) => context.Guard(async () =>
        {
            var key = await context.GameKeyAsync(result.GetValue(game)!, token).ConfigureAwait(false);
            var count = await Store(context, result).DeleteProfileAsync(key, result.GetValue(name)!, token)
                .ConfigureAwait(false);
            await context.Output.WriteLineAsync($"Deleted {result.GetValue(name)}: {count} snapshots forgotten. Run `prune` to free the space.")
                .ConfigureAwait(false);
            return CliApp.Ok;
        }));
        return command;
    }

    private static Command Retention(CliContext context)
    {
        var (game, name) = (GameArgument(), NameArgument("The profile."));
        var keepLast = new Option<int?>("--keep-last") { Description = "Keep this many of the newest snapshots (0: no limit)." };
        var keepDays = new Option<int?>("--keep-days") { Description = "Keep every snapshot younger than this many days (0: no limit)." };
        var command = new Command("retention", "Show or set which snapshots of a profile are kept.")
        {
            game,
            name,
            keepLast,
            keepDays,
        };
        command.SetAction((result, token) => context.Guard(async () =>
        {
            var key = await context.GameKeyAsync(result.GetValue(game)!, token).ConfigureAwait(false);
            var profile = result.GetValue(name)!;
            var store = Store(context, result);
            var current = await store.RetentionAsync(key, profile, token).ConfigureAwait(false);
            if (result.GetValue(keepLast) is null && result.GetValue(keepDays) is null)
            {
                await context.Output.WriteLineAsync($"{profile}: {Describe(current)}").ConfigureAwait(false);
                return CliApp.Ok;
            }

            var policy = new RetentionPolicy(result.GetValue(keepLast) ?? current.KeepLast,
                result.GetValue(keepDays) ?? current.KeepDays).Normalized();
            var forgotten = await store.SetRetentionAsync(key, profile, policy, token).ConfigureAwait(false);
            await context.Output.WriteLineAsync($"{profile}: {Describe(policy)}; {forgotten} snapshots forgotten.")
                .ConfigureAwait(false);
            return CliApp.Ok;
        }));
        return command;
    }

    internal static string Describe(RetentionPolicy policy) => policy.Normalized() switch
    {
        { KeepsAll: true } => "keeps every snapshot",
        { KeepLast: { } last, KeepDays: { } days } => $"keeps the newest {last} and those under {days} days old",
        { KeepLast: { } last } => $"keeps the newest {last}",
        { KeepDays: { } days } => $"keeps those under {days} days old",
        _ => "keeps every snapshot",
    };

    private static Argument<string> GameArgument() => new("game") { Description = "The game's title, or a unique part of it." };

    private static Argument<string> NameArgument(string description) => new("name") { Description = description };

    private static VaultSaveStore Store(CliContext context, ParseResult result) => new(context.VaultPath(result));
}
