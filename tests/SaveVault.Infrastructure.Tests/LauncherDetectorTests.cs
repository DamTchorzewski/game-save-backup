using Microsoft.Data.Sqlite;

using SaveVault.Domain.Games;
using SaveVault.Infrastructure.Games.Launchers;

namespace SaveVault.Infrastructure.Tests;

/// <summary>Each detector against the launcher files in Fixtures/; they run the same on Windows and Linux.</summary>
public sealed class LauncherDetectorTests : IDisposable
{
    private readonly Fixture _fixture = new();

    private LauncherLocations Locations => new(
        SteamRoots: [_fixture["steam"]],
        EpicManifestFolders: [_fixture["epic/manifests"]],
        HeroicConfigFolders: [_fixture["heroic"]],
        LegendaryConfigFolders: [],
        LutrisDataFolders: [_fixture["lutris/data"]],
        LutrisConfigFolders: [],
        EaLibraryFolders: [_fixture["ea/library"]],
        XboxLibraryFolders: [_fixture["xbox/XboxGames"]]);

    [Fact]
    public async Task Ubisoft_reads_the_installs_in_the_registry()
    {
        var registry = new FakeRegistry();
        registry.Add(UbisoftDetector.LauncherKey, ("InstallDir", _fixture["ubisoft"]));
        registry.Add(UbisoftDetector.InstallsKey + @"\5595", ("InstallDir", _fixture["ubisoft/games/Starfall Tactics"] + "/"));
        registry.Add(UbisoftDetector.InstallsKey + @"\9999", ("InstallDir", _fixture["ubisoft/games/Removed"]));

        var games = await new UbisoftDetector(registry).DetectAsync(TestContext.Current.CancellationToken);

        Assert.Equal(new InstalledGame("Starfall Tactics", Store.Ubisoft, "Ubisoft Connect", "5595",
            _fixture["ubisoft/games/Starfall Tactics"], _fixture["ubisoft"]), Assert.Single(games));
    }

    [Fact]
    public async Task Ea_reads_installer_data_in_the_libraries_and_skips_other_folders()
    {
        var games = await new EaDetector(Locations).DetectAsync(TestContext.Current.CancellationToken);

        Assert.Equal(new InstalledGame("Tidebreaker", Store.Ea, "EA app", "1234567",
            _fixture["ea/library/Tidebreaker"], _fixture["ea/library"]), Assert.Single(games));
    }

    [Fact]
    public void Ea_finds_the_download_folder_set_in_the_app()
    {
        var settings = Path.Combine(_fixture.Root, "ea-settings");
        Directory.CreateDirectory(settings);
        File.WriteAllLines(Path.Combine(settings, "user_1001.ini"), ["user.locale=en_US", @"user.downloadinplacedir=D:\EA Library\"]);

        Assert.Equal([@"D:\EA Library\"], EaDetector.DownloadFolders(settings));
        Assert.Empty(EaDetector.DownloadFolders(Path.Combine(settings, "missing")));
    }

    [Fact]
    public async Task Xbox_reads_the_game_configs_and_names_a_broken_one_by_its_folder()
    {
        var games = await new XboxDetector(Locations).DetectAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["Broken", "Neon Drift 2088"], games.Select(g => g.Title).Order());
        var neon = games.Single(g => g.Title == "Neon Drift 2088");
        Assert.Equal((Store.Microsoft, "Fictional.NeonDrift2088", _fixture["xbox/XboxGames/Neon Drift 2088"]),
            (neon.Store, neon.StoreGameId, neon.InstallDir));
    }

    [Fact]
    public void Xbox_gaming_root_files_list_their_library_folders()
    {
        byte[] file = [.. "RGBX"u8, 2, 0, 0, 0, .. System.Text.Encoding.Unicode.GetBytes("XboxGames\0\\Games\\Xbox\0")];

        Assert.Equal(["XboxGames", "Games\\Xbox"], XboxDetector.ParseGamingRoot(file));
        Assert.Empty(XboxDetector.ParseGamingRoot("nope"u8));
    }

    [Fact]
    public async Task Steam_reads_every_library_and_skips_tools_and_broken_manifests()
    {
        var games = await new SteamDetector(Locations).DetectAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["Hollow Depths", "Lantern Keep"], games.Select(g => g.Title).Order().ToArray());
        var hollow = games.Single(g => g.StoreGameId == "4242");
        Assert.Equal(Store.Steam, hollow.Store);
        Assert.Equal(_fixture["steam/steamapps/common/Hollow Depths"], hollow.InstallDir);
        Assert.Equal(_fixture["steam"], hollow.Root);
        Assert.Equal(_fixture["steam/steamapps/compatdata/4242/pfx"], hollow.WinePrefix);
        var lantern = games.Single(g => g.StoreGameId == "4243");
        Assert.Equal(_fixture["steam"], lantern.Root);
        Assert.Equal(_fixture["steam-library/steamapps/common/Lantern Keep"], lantern.InstallDir);
        Assert.Null(lantern.WinePrefix);
    }

    [Fact]
    public void Steam_lists_a_library_once_and_leaves_out_missing_drives()
    {
        var libraries = new SteamDetector(Locations with { SteamRoots = [_fixture["steam"], _fixture["steam"]] })
            .Libraries();

        Assert.Equal([(_fixture["steam"], _fixture["steam"]), (_fixture["steam"], _fixture["steam-library"])],
            libraries);
    }

    [Fact]
    public async Task Epic_reads_the_item_files_and_skips_unfinished_installs()
    {
        var games = await new EpicDetector(Locations).DetectAsync(TestContext.Current.CancellationToken);

        var game = Assert.Single(games);
        Assert.Equal(new InstalledGame("Skyward Run", Store.Epic, "Epic Games", "Falcon",
            _fixture["epic/games/Skyward Run"], _fixture["epic/games"]), game);
    }

    [Fact]
    public async Task Gog_reads_the_registry_and_skips_removed_folders()
    {
        var registry = new FakeRegistry();
        registry.Add(GogDetector.GamesKey + @"\1207658924", ("gameName", "Brass Orchard"),
            ("path", _fixture["heroic/games/Brass Orchard"]), ("gameID", "1207658924"));
        registry.Add(GogDetector.GamesKey + @"\1", ("gameName", "Uninstalled"), ("path", _fixture["nothing-here"]));

        var games = await new GogDetector(registry).DetectAsync(TestContext.Current.CancellationToken);

        var game = Assert.Single(games);
        Assert.Equal(("Brass Orchard", Store.Gog, "1207658924"), (game.Title, game.Store, game.StoreGameId));
    }

    [Fact]
    public async Task Heroic_reads_epic_and_gog_games_and_the_proton_prefix()
    {
        var games = await new HeroicDetector(Locations).DetectAsync(TestContext.Current.CancellationToken);

        var tide = games.Single(g => g.Store == Store.Epic);
        Assert.Equal(("Tide Tales", "Tide", "Heroic"), (tide.Title, tide.StoreGameId, tide.Launcher));
        Assert.Equal(_fixture["heroic/prefixes/Tide Tales/pfx"], tide.WinePrefix);
        var brass = games.Single(g => g.Store == Store.Gog);
        Assert.Equal(("Brass Orchard", "1207658924"), (brass.Title, brass.StoreGameId));
        Assert.Null(brass.WinePrefix);
    }

    [Fact]
    public async Task Heroic_reports_a_damaged_file_instead_of_guessing()
    {
        await File.WriteAllTextAsync(_fixture["heroic/gog_store/installed.json"], "{ not json",
            TestContext.Current.CancellationToken);

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            new HeroicDetector(Locations).DetectAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Lutris_reads_installed_games_and_the_wine_prefix_from_the_yaml()
    {
        CreateLutrisDatabase(_fixture["lutris/data/pga.db"],
            ("Ember Saga", "ember-saga", "", "ember-saga-1700000000", 1),
            ("Removed Game", "removed-game", "/games/removed", "removed-game-1", 0));

        var games = await new LutrisDetector(Locations).DetectAsync(TestContext.Current.CancellationToken);

        var ember = Assert.Single(games);
        Assert.Equal(("Ember Saga", "ember-saga", Store.Other), (ember.Title, ember.StoreGameId, ember.Store));
        Assert.Equal(_fixture["lutris/prefix"], ember.WinePrefix);
        Assert.Equal(_fixture["lutris/prefix"], ember.InstallDir);
    }

    [Fact]
    public async Task Missing_launchers_find_nothing()
    {
        var none = new LauncherLocations([], [], [], [], [], []);
        var ct = TestContext.Current.CancellationToken;

        Assert.Empty(await new SteamDetector(none).DetectAsync(ct));
        Assert.Empty(await new EpicDetector(none).DetectAsync(ct));
        Assert.Empty(await new HeroicDetector(none).DetectAsync(ct));
        Assert.Empty(await new LutrisDetector(none).DetectAsync(ct));
        Assert.Empty(await new GogDetector(new FakeRegistry()).DetectAsync(ct));
    }

    internal static void CreateLutrisDatabase(string file,
        params (string Name, string Slug, string Directory, string ConfigPath, int Installed)[] rows)
    {
        using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = file,
            Pooling = false,
        }.ToString()))
        {
            connection.Open();
            using var create = connection.CreateCommand();
            // The columns of Lutris' games table that the detector reads, plus a few it ignores.
            create.CommandText = """
                CREATE TABLE games (id INTEGER PRIMARY KEY, name TEXT, slug TEXT, installer_slug TEXT,
                  platform TEXT, runner TEXT, directory TEXT, installed INTEGER, configpath TEXT, playtime REAL)
                """;
            create.ExecuteNonQuery();
            foreach (var row in rows)
            {
                using var insert = connection.CreateCommand();
                insert.CommandText = """
                    INSERT INTO games (name, slug, runner, directory, installed, configpath)
                    VALUES ($name, $slug, 'wine', $directory, $installed, $config)
                    """;
                insert.Parameters.AddWithValue("$name", row.Name);
                insert.Parameters.AddWithValue("$slug", row.Slug);
                insert.Parameters.AddWithValue("$directory", row.Directory);
                insert.Parameters.AddWithValue("$installed", row.Installed);
                insert.Parameters.AddWithValue("$config", row.ConfigPath);
                insert.ExecuteNonQuery();
            }
        }
    }

    public void Dispose() => _fixture.Dispose();
}

internal sealed class FakeRegistry : IWindowsRegistry
{
    private readonly Dictionary<string, Dictionary<string, string>> _keys = new(StringComparer.OrdinalIgnoreCase);

    public void Add(string key, params (string Name, string Value)[] values) =>
        _keys[key] = values.ToDictionary(v => v.Name, v => v.Value, StringComparer.OrdinalIgnoreCase);

    public string? GetString(RegistryHive hive, string key, string name) =>
        _keys.TryGetValue(key, out var values) ? values.GetValueOrDefault(name) : null;

    public IReadOnlyList<string> GetSubKeyNames(RegistryHive hive, string key) =>
    [
        .. _keys.Keys
            .Where(k => k.StartsWith(key + "\\", StringComparison.OrdinalIgnoreCase))
            .Select(k => k[(key.Length + 1)..])
            .Where(k => !k.Contains('\\', StringComparison.Ordinal)),
    ];
}
