using System.CommandLine;
using System.Globalization;

using Microsoft.Extensions.Logging.Abstractions;

using SaveVault.Application.Games;
using SaveVault.Application.Saves;
using SaveVault.Domain.Games;
using SaveVault.Infrastructure.Games;
using SaveVault.Infrastructure.Platform;
using SaveVault.Storage;
using SaveVault.Storage.Snapshots;

namespace SaveVault.Cli;

/// <summary>
/// `savevault-cli`: the store's operations from a terminal. Exit codes: 0 done, 1 error, 2 a check found problems.
/// </summary>
public static class CliApp
{
    public const int Ok = 0;
    public const int Error = 1;
    public const int Unhealthy = 2;

    public static async Task<int> RunAsync(string[] args, TextWriter output, TextWriter error,
        AppPaths? paths = null, Func<ScanGames>? scanner = null, CancellationToken cancellationToken = default)
    {
        var appPaths = paths ?? AppPaths.ForCurrentUser();
        paths = appPaths;
        scanner ??= () => GameScanner.Create(appPaths, GameScanner.CreateHttpClient(), NullLoggerFactory.Instance);
        var vaultOption = new Option<string>("--vault", "-v")
        {
            Description = "The vault folder (default: the app's vault in the user data folder).",
            Recursive = true,
            DefaultValueFactory = _ => paths.DefaultVault,
        };

        var root = new RootCommand("SaveVault: versioned, deduplicated backups of game saves.");
        root.Options.Add(vaultOption);
        var context = new CliContext(vaultOption, output, error, scanner, appPaths);
        root.Subcommands.Add(VaultCommands.Build(context));
        root.Subcommands.Add(GamesCommand.Build(context));
        root.Subcommands.Add(BackupCommand.Build(context));
        root.Subcommands.Add(SnapshotCommands.BuildList(context));
        root.Subcommands.Add(SnapshotCommands.BuildShow(context));
        root.Subcommands.Add(SnapshotCommands.BuildDiff(context));
        root.Subcommands.Add(RestoreCommand.Build(context));
        root.Subcommands.Add(MaintenanceCommands.BuildForget(context));
        root.Subcommands.Add(MaintenanceCommands.BuildPrune(context));
        root.Subcommands.Add(MaintenanceCommands.BuildCheck(context));
        root.Subcommands.Add(CloudCommands.Build(context));
        root.Subcommands.Add(GameCommands.BuildProfiles(context));
        root.Subcommands.Add(GameCommands.BuildXbox(context));

        var parsed = root.Parse(args);
        return await parsed.InvokeAsync(new InvocationConfiguration { Output = output, Error = error },
            cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>What every command needs: the vault option and the output.</summary>
internal sealed record CliContext(
    Option<string> VaultOption,
    TextWriter Output,
    TextWriter Error,
    Func<ScanGames> Scanner,
    AppPaths Paths)
{
    public Vault OpenVault(ParseResult result) => Vault.Open(result.GetValue(VaultOption)!);

    public string VaultPath(ParseResult result) => result.GetValue(VaultOption)!;

    /// <summary>
    /// The detected game a title names: the one with that exact title, else the only one whose title contains it.
    /// </summary>
    public async Task<DetectedGame> FindGameAsync(string title, CancellationToken cancellationToken)
    {
        var scan = await Scanner().RunAsync(new ScanOptions(false, true), cancellationToken).ConfigureAwait(false);
        var exact = scan.Games.Where(g => string.Equals(g.Title, title, StringComparison.OrdinalIgnoreCase)).ToList();
        var matches = exact.Count > 0
            ? exact
            : [.. scan.Games.Where(g => g.Title.Contains(title, StringComparison.OrdinalIgnoreCase))];
        return matches.Count switch
        {
            1 => matches[0],
            0 => throw new VaultException($"No detected game is called '{title}'; `games` lists them."),
            _ when matches.Select(g => GameKey.Of(g)).Distinct(StringComparer.Ordinal).Count() == 1 =>
                matches.FirstOrDefault(g => g.Installation is not null) ?? matches[0],
            _ => throw new VaultException(
                $"'{title}' matches {matches.Count} games: {string.Join(", ", matches.Take(5).Select(g => g.Title))}. Give more of the title."),
        };
    }

    /// <summary>The history key of a game: a detected one by title, else the title itself (a game no longer here).</summary>
    public async Task<string> GameKeyAsync(string title, CancellationToken cancellationToken)
    {
        try
        {
            return GameKey.Of(await FindGameAsync(title, cancellationToken).ConfigureAwait(false));
        }
        catch (VaultException)
        {
            return GameKey.Of(title);
        }
    }

    /// <summary>Runs a command body; store errors become one line on stderr and exit code 1.</summary>
    public async Task<int> Guard(Func<Task<int>> body)
    {
        try
        {
            return await body().ConfigureAwait(false);
        }
        catch (VaultException ex)
        {
            await Error.WriteLineAsync($"error: {ex.Message}").ConfigureAwait(false);
            return CliApp.Error;
        }
        catch (IOException ex)
        {
            await Error.WriteLineAsync($"error: {ex.Message}").ConfigureAwait(false);
            return CliApp.Error;
        }
        catch (UnauthorizedAccessException ex)
        {
            await Error.WriteLineAsync($"error: {ex.Message}").ConfigureAwait(false);
            return CliApp.Error;
        }
        catch (HttpRequestException ex)
        {
            await Error.WriteLineAsync($"error: {ex.Message}").ConfigureAwait(false);
            return CliApp.Error;
        }
        catch (InvalidDataException ex)
        {
            await Error.WriteLineAsync($"error: {ex.Message}").ConfigureAwait(false);
            return CliApp.Error;
        }
    }

    /// <summary>Parses `name=folder` pairs.</summary>
    public static IReadOnlyList<(string Name, string Directory)> ParsePairs(IEnumerable<string>? values, string what)
    {
        var pairs = new List<(string, string)>();
        foreach (var value in values ?? [])
        {
            var split = value.IndexOf('=', StringComparison.Ordinal);
            if (split <= 0 || split == value.Length - 1)
            {
                throw new VaultException($"{what} '{value}' must look like name=folder.");
            }

            pairs.Add((value[..split], value[(split + 1)..]));
        }

        return pairs;
    }

    public static string Size(long bytes)
    {
        string[] units = ["B", "KiB", "MiB", "GiB", "TiB"];
        double value = bytes;
        var unit = 0;
        while (Math.Abs(value) >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return unit == 0
            ? string.Create(CultureInfo.InvariantCulture, $"{bytes} B")
            : string.Create(CultureInfo.InvariantCulture, $"{value:0.0} {units[unit]}");
    }

    public static string Time(DateTimeOffset time) =>
        time.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    public static string Describe(SnapshotEntry entry) => string.Create(CultureInfo.InvariantCulture,
        $"{entry.Id.ToShortString()}  {Time(entry.Snapshot.Time)}  {entry.Snapshot.FileCount,5} files  {Size(entry.Snapshot.TotalSize),10}  {string.Join(',', entry.Snapshot.Tags)}");
}
