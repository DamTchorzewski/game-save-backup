using System.CommandLine;
using System.Globalization;

using SaveVault.Application.Games;
using SaveVault.Domain.Games;

namespace SaveVault.Cli;

internal static class GamesCommand
{
    public static Command Build(CliContext context)
    {
        var refresh = new Option<bool>("--refresh")
        {
            Description = "Download the save-location manifest now, even if it was checked today.",
        };
        var installedOnly = new Option<bool>("--installed-only")
        {
            Description = "Leave out games that are not installed but left saves behind.",
        };
        var paths = new Option<bool>("--paths") { Description = "List the save files and folders of each game." };
        var filter = new Argument<string?>("title")
        {
            Description = "Show only games whose title contains this text.",
            Arity = ArgumentArity.ZeroOrOne,
        };

        var games = new Command("games", "Find installed games and their saves (Steam, Epic, GOG, Heroic, Lutris, Ubisoft, EA, Xbox).")
        {
            refresh,
            installedOnly,
            paths,
            filter,
        };
        games.SetAction((result, cancellationToken) => context.Guard(async () =>
        {
            var scan = await context.Scanner().RunAsync(
                new ScanOptions(result.GetValue(refresh), !result.GetValue(installedOnly)), cancellationToken)
                .ConfigureAwait(false);
            var text = result.GetValue(filter);
            var shown = scan.Games
                .Where(g => text is null || g.Title.Contains(text, StringComparison.OrdinalIgnoreCase))
                .ToList();

            foreach (var game in shown)
            {
                var source = game.Installation?.Launcher ?? (game.HasSaves ? "not installed" : "custom");
                var size = game.Locations.Sum(SizeOf);
                await context.Output.WriteLineAsync(string.Create(CultureInfo.InvariantCulture,
                    $"{Trim(game.Title, 40),-40}  {source,-13}  {game.Locations.Count,3} paths  {CliContext.Size(size),10}"))
                    .ConfigureAwait(false);
                if (result.GetValue(paths))
                {
                    foreach (var location in game.Locations)
                    {
                        var kind = location.Kind == SaveKind.Config ? " (settings)" : "";
                        await context.Output.WriteLineAsync($"    {location.Path}{kind}").ConfigureAwait(false);
                    }
                }
            }

            await context.Output.WriteLineAsync(string.Create(CultureInfo.InvariantCulture,
                $"{shown.Count} games, {shown.Count(g => g.HasSaves)} with saves; manifest: {scan.ManifestGames} games; {scan.Duration.TotalSeconds:0.0} s"))
                .ConfigureAwait(false);
            if (scan.ManifestGames == 0)
            {
                await context.Error.WriteLineAsync(
                    "note: the save-location manifest is not downloaded yet (offline?); only custom games were matched.")
                    .ConfigureAwait(false);
            }

            foreach (var problem in scan.Problems)
            {
                await context.Error.WriteLineAsync($"warning: {problem}").ConfigureAwait(false);
            }

            return CliApp.Ok;
        }));

        return games;
    }

    private static string Trim(string text, int width) => text.Length <= width ? text : text[..(width - 1)] + "…";

    private static long SizeOf(SaveLocation location)
    {
        try
        {
            if (!location.IsDirectory)
            {
                return new FileInfo(location.Path).Length;
            }

            return new DirectoryInfo(location.Path)
                .EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true })
                .Sum(f => f.Length);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }
}
