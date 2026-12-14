using System.CommandLine;

using SaveVault.Storage;

namespace SaveVault.Cli;

internal static class RestoreCommand
{
    public static Command Build(CliContext context)
    {
        var id = new Argument<string>("snapshot") { Description = "Snapshot id or a unique prefix of it." };
        var targets = new Option<string[]>("--target")
        {
            Description = "Where to restore a root of the snapshot, as name=folder. Repeatable. Default: every root "
                          + "to a folder of its name under the current folder.",
        };
        var keepExtra = new Option<bool>("--keep-extra")
        {
            Description = "Keep files in the target folders that are not in the snapshot (default: remove them).",
        };
        var noSafety = new Option<bool>("--no-safety-snapshot")
        {
            Description = "Do not snapshot the target folders before restoring (not recommended).",
        };

        var command = new Command("restore", "Restore a snapshot. The target folders are snapshotted first.")
        {
            id, targets, keepExtra, noSafety,
        };
        command.SetAction((result, token) => context.Guard(async () =>
        {
            using var vault = context.OpenVault(result);
            var snapshotId = vault.ResolveSnapshotId(result.GetValue(id)!);
            var snapshot = vault.GetSnapshot(snapshotId);
            var pairs = CliContext.ParsePairs(result.GetValue(targets), "Target");
            if (pairs.Count == 0)
            {
                pairs = [.. snapshot.Roots.Select(r => (r.Name, Path.Combine(Environment.CurrentDirectory, r.Name)))];
            }

            var existing = pairs.Where(p => Directory.Exists(p.Directory)).ToList();
            if (!result.GetValue(noSafety) && existing.Count > 0)
            {
                var safety = await vault.BackupAsync(new BackupRequest(
                    [.. existing.Select(p => new BackupSource(p.Name, p.Directory))])
                {
                    Tags = ["safety"],
                    Meta = new Dictionary<string, string> { ["before-restore"] = snapshotId.ToString() },
                }, token).ConfigureAwait(false);
                await context.Output.WriteLineAsync($"Safety snapshot {safety.Id.ToShortString()} of the current files.")
                    .ConfigureAwait(false);
            }

            var restoreTargets = pairs.Select(p => new RestoreTarget(p.Name, p.Directory,
                result.GetValue(keepExtra) || !Directory.Exists(p.Directory)
                    ? null
                    : [.. Directory.EnumerateFiles(p.Directory, "*", SearchOption.AllDirectories)
                        .Select(f => Path.GetRelativePath(p.Directory, f).Replace(Path.DirectorySeparatorChar, '/'))]))
                .ToList();
            var restored = await vault.RestoreAsync(snapshotId, restoreTargets, token).ConfigureAwait(false);
            await context.Output.WriteLineAsync(
                $"Restored {snapshotId.ToShortString()}: {restored.Written} written, {restored.Unchanged} unchanged, "
                + $"{restored.Deleted} removed.").ConfigureAwait(false);
            return CliApp.Ok;
        }));
        return command;
    }
}
