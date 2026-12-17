using System.CommandLine;
using System.Globalization;

using Microsoft.Extensions.Logging.Abstractions;

using SaveVault.Infrastructure.Cloud;
using SaveVault.Infrastructure.Games;
using SaveVault.Infrastructure.Settings;
using SaveVault.Storage;

namespace SaveVault.Cli;

/// <summary>
/// `cloud`: the encrypted cloud copy (docs/cloud-sync.md). The passphrase comes from SAVEVAULT_PASSPHRASE or the first
/// line of standard input, never from an argument (arguments end up in shell history and process lists).
/// </summary>
internal static class CloudCommands
{
    public const string PassphraseVariable = "SAVEVAULT_PASSPHRASE";

    public static Command Build(CliContext context)
    {
        var cloud = new Command("cloud", "Sync the vault, encrypted, to a folder or an rclone remote.");
        var location = new Argument<string>("location")
        {
            Description = "A folder (D:\\Backup\\SaveVault, /mnt/nas/SaveVault) or with --rclone a remote path (gdrive:SaveVault).",
        };
        var rclone = new Option<bool>("--rclone") { Description = "The location is an rclone remote path." };

        var setup = new Command("setup", "Create a cloud vault there, or connect to the one that is there.");
        setup.Arguments.Add(location);
        setup.Options.Add(rclone);
        setup.SetAction((result, cancellationToken) => context.Guard(async () =>
        {
            var service = Service(context);
            var kind = result.GetValue(rclone) ? CloudKind.Rclone : CloudKind.Folder;
            var where = result.GetValue(location)!;
            var secret = await SecretAsync().ConfigureAwait(false);
            CloudTarget target;
            if (await service.FindAsync(kind, where, cancellationToken).ConfigureAwait(false) is null)
            {
                (target, var recovery) = await service.CreateAsync(kind, where, secret, cancellationToken).ConfigureAwait(false);
                await context.Output.WriteLineAsync($"""
                    Created an encrypted cloud vault in {where}.

                    Recovery key (shown once; keep it somewhere safe, it unlocks the cloud if the passphrase is lost):
                    {recovery}
                    """).ConfigureAwait(false);
            }
            else
            {
                target = await service.ConnectAsync(kind, where, secret, cancellationToken).ConfigureAwait(false);
                await context.Output.WriteLineAsync($"Connected to the cloud vault in {where}.").ConfigureAwait(false);
            }

            var settings = new SettingsFile(context.Paths.Settings);
            settings.Save(settings.Load() with { Clouds = [target] });
            return CliApp.Ok;
        }));

        var add = new Command("add", "Add another place for the same encrypted cloud vault (a NAS and a cloud drive at once).");
        add.Arguments.Add(location);
        add.Options.Add(rclone);
        add.SetAction((result, cancellationToken) => context.Guard(async () =>
        {
            var settings = new SettingsFile(context.Paths.Settings);
            var current = settings.Load();
            var first = current.Cloud
                ?? throw new VaultException("No cloud is set up; run `savevault-cli cloud setup` first.");
            var kind = result.GetValue(rclone) ? CloudKind.Rclone : CloudKind.Folder;
            var where = result.GetValue(location)!;
            if (current.Clouds.Any(c => c.Kind == kind && c.Location == where))
            {
                throw new VaultException($"{where} is already one of the places.");
            }

            var target = await Service(context).AddDestinationAsync(first, kind, where, cancellationToken).ConfigureAwait(false);
            settings.Save(current with { Clouds = [.. current.Clouds, target] });
            await context.Output.WriteLineAsync($"Added {where}. The next sync fills it.").ConfigureAwait(false);
            return CliApp.Ok;
        }));

        var removed = new Argument<string>("location") { Description = "The place to stop syncing with, as `cloud status` lists it." };
        var remove = new Command("remove", "Stop syncing with one place; the files there stay.") { removed };
        remove.SetAction((result, _) => context.Guard(async () =>
        {
            var settings = new SettingsFile(context.Paths.Settings);
            var current = settings.Load();
            var where = result.GetValue(removed)!;
            var target = current.Clouds.FirstOrDefault(c => c.Location == where)
                ?? throw new VaultException($"{where} is not one of the places.");
            var service = Service(context);
            service.Forget(target);
            var rest = current.Clouds.Where(c => c != target).ToList();
            if (rest.Count == 0)
            {
                service.Disconnect();
            }

            settings.Save(current with { Clouds = rest });
            await context.Output.WriteLineAsync($"Removed {where}. The files there were not touched.").ConfigureAwait(false);
            return CliApp.Ok;
        }));

        var sync = new Command("sync", "Upload new snapshots and download those made on other machines, with every place.");
        sync.SetAction((result, cancellationToken) => context.Guard(async () =>
        {
            var targets = new SettingsFile(context.Paths.Settings).Load().Clouds;
            if (targets.Count == 0)
            {
                throw new VaultException("No cloud is set up; run `savevault-cli cloud setup` first.");
            }

            var service = Service(context);
            var failed = 0;
            foreach (var target in targets)
            {
                try
                {
                    var r = await service.SyncAsync(context.VaultPath(result), target, null, cancellationToken).ConfigureAwait(false);
                    await context.Output.WriteLineAsync(string.Create(CultureInfo.InvariantCulture,
                        $"Synced with {target.Location}: {r.Uploaded} files up ({CliContext.Size(r.BytesUp)}), {r.Downloaded} down ({CliContext.Size(r.BytesDown)}), {r.DeletedRemote} deleted there, {r.ForgottenLocal} snapshots pruned elsewhere; {r.Snapshots} snapshots."))
                        .ConfigureAwait(false);
                }
                catch (VaultException ex) when (targets.Count > 1)
                {
                    failed++;
                    await context.Error.WriteLineAsync($"{target.Location}: {ex.Message}").ConfigureAwait(false);
                }
            }

            return failed == 0 ? CliApp.Ok : throw new VaultException($"{failed} of {targets.Count} places failed.");
        }));

        var status = new Command("status", "Show the places of the cloud copy and how the last sync with each went.");
        status.SetAction((_, _) => context.Guard(async () =>
        {
            var targets = new SettingsFile(context.Paths.Settings).Load().Clouds;
            if (targets.Count == 0)
            {
                await context.Output.WriteLineAsync("No cloud is set up.").ConfigureAwait(false);
                return CliApp.Ok;
            }

            var service = Service(context);
            var book = CloudService.Read(context.Paths.CloudStatus);
            await context.Output.WriteLineAsync(
                $"Unlocked    {(service.IsUnlocked(targets[0]) ? "yes" : "no: run cloud setup again")}").ConfigureAwait(false);
            foreach (var target in targets)
            {
                var last = book.Of(target);
                await context.Output.WriteLineAsync(string.Create(CultureInfo.InvariantCulture, $"""

                    Cloud       {target.Location} ({target.Kind})
                    Last sync   {last?.LastSuccess?.ToString("u", CultureInfo.InvariantCulture) ?? "never"}
                    Last error  {last?.Error ?? "none"}
                    """)).ConfigureAwait(false);
            }

            return CliApp.Ok;
        }));

        var disconnect = new Command("disconnect", "Stop syncing and forget the key on this machine; the cloud copy stays.");
        disconnect.SetAction((_, _) => context.Guard(async () =>
        {
            Service(context).Disconnect();
            var settings = new SettingsFile(context.Paths.Settings);
            settings.Save(settings.Load() with { Clouds = [] });
            await context.Output.WriteLineAsync("Disconnected. The cloud copy was not touched.").ConfigureAwait(false);
            return CliApp.Ok;
        }));

        var install = new Command("install-rclone", $"Download rclone {RcloneTool.Version} (checked against its pinned checksum).");
        install.SetAction((_, cancellationToken) => context.Guard(async () =>
        {
            using var http = GameScanner.CreateHttpClient();
            var path = await new RcloneTool(context.Paths.Tools).EnsureAsync(http, null, cancellationToken).ConfigureAwait(false);
            await context.Output.WriteLineAsync(path).ConfigureAwait(false);
            return CliApp.Ok;
        }));

        cloud.Subcommands.Add(setup);
        cloud.Subcommands.Add(add);
        cloud.Subcommands.Add(remove);
        cloud.Subcommands.Add(sync);
        cloud.Subcommands.Add(status);
        cloud.Subcommands.Add(disconnect);
        cloud.Subcommands.Add(install);
        return cloud;
    }

    private static CloudService Service(CliContext context) =>
        new(context.Paths, GameScanner.CreateHttpClient(), TimeProvider.System, NullLogger<CloudService>.Instance);

    private static async Task<string> SecretAsync()
    {
        var secret = Environment.GetEnvironmentVariable(PassphraseVariable);
        if (string.IsNullOrEmpty(secret))
        {
            secret = await Console.In.ReadLineAsync().ConfigureAwait(false);
        }

        return string.IsNullOrEmpty(secret)
            ? throw new VaultException($"Give the passphrase (or the recovery key) in {PassphraseVariable} or on standard input.")
            : secret;
    }
}
