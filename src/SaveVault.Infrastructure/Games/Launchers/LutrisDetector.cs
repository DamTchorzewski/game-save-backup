using Microsoft.Data.Sqlite;

using SaveVault.Application.Games;
using SaveVault.Domain.Games;

using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace SaveVault.Infrastructure.Games.Launchers;

/// <summary>
/// Lutris on Linux: the installed games in the <c>games</c> table of <c>pga.db</c> (name, slug, runner, directory,
/// configpath), and each game's <c>games/&lt;configpath&gt;.yml</c> for the Wine prefix (<c>game.prefix</c>).
/// </summary>
public sealed class LutrisDetector(LauncherLocations locations) : ILauncherDetector
{
    public string Name => "Lutris";

    public Task<IReadOnlyList<InstalledGame>> DetectAsync(CancellationToken cancellationToken)
    {
        var games = new Dictionary<string, InstalledGame>(StringComparer.Ordinal);
        foreach (var data in locations.LutrisDataFolders)
        {
            var database = Path.Combine(data, "pga.db");
            if (!File.Exists(database))
            {
                continue;
            }

            foreach (var row in ReadRows(database))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var config = row.ConfigPath is null ? null : ReadConfig(data, row.ConfigPath);
                var prefix = config?.Prefix is { } p && Directory.Exists(Path.Combine(p, "drive_c"))
                    ? PathText.Normalize(p)
                    : null;
                var directory = !string.IsNullOrEmpty(row.Directory)
                    ? row.Directory
                    : prefix ?? (config?.Exe is { } exe ? Path.GetDirectoryName(exe) : null);
                if (string.IsNullOrEmpty(directory))
                {
                    continue;
                }

                var install = PathText.Normalize(directory);
                games.TryAdd(row.Slug, new InstalledGame(row.Name, Store.Other, "Lutris", row.Slug, install,
                    EpicDetector.Parent(install), prefix));
            }
        }

        return Task.FromResult<IReadOnlyList<InstalledGame>>([.. games.Values]);
    }

    private sealed record Row(string Name, string Slug, string? Directory, string? ConfigPath);

    private sealed record GameConfig(string? Prefix, string? Exe);

    private static List<Row> ReadRows(string database)
    {
        // Read-only and without a pool: Lutris may be running, and the file must not stay open after the scan.
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = database,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
        }.ToString();
        try
        {
            using var connection = new SqliteConnection(connectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText =
                "SELECT name, slug, directory, configpath FROM games WHERE installed = 1 AND slug IS NOT NULL";
            using var reader = command.ExecuteReader();
            var rows = new List<Row>();
            while (reader.Read())
            {
                rows.Add(new Row(
                    reader.IsDBNull(0) ? reader.GetString(1) : reader.GetString(0),
                    reader.GetString(1),
                    reader.IsDBNull(2) ? null : reader.GetString(2),
                    reader.IsDBNull(3) ? null : reader.GetString(3)));
            }

            return rows;
        }
        catch (SqliteException ex)
        {
            throw new InvalidDataException($"{database} could not be read: {ex.Message}", ex);
        }
    }

    /// <summary>The game's YAML: in the data folder (Lutris 0.5.13+) or in the config folder (older versions).</summary>
    private GameConfig? ReadConfig(string data, string configPath)
    {
        var candidates = new[] { Path.Combine(data, "games", configPath + ".yml") }
            .Concat(locations.LutrisConfigFolders.Select(c => Path.Combine(c, "games", configPath + ".yml")));
        var file = candidates.FirstOrDefault(File.Exists);
        if (file is null)
        {
            return null;
        }

        try
        {
            var stream = new YamlStream();
            using (var reader = new StreamReader(file))
            {
                stream.Load(reader);
            }

            if (stream.Documents.Count == 0 || stream.Documents[0].RootNode is not YamlMappingNode root
                                            || !root.Children.TryGetValue("game", out var gameNode)
                                            || gameNode is not YamlMappingNode game)
            {
                return null;
            }

            return new GameConfig(Scalar(game, "prefix"), Scalar(game, "exe"));
        }
        catch (YamlException)
        {
            return null;
        }
    }

    private static string? Scalar(YamlMappingNode node, string key) =>
        node.Children.TryGetValue(key, out var value) && value is YamlScalarNode { Value: { Length: > 0 } text }
            ? text
            : null;
}
