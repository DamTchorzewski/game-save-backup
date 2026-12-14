using Microsoft.Extensions.Logging.Abstractions;

using SaveVault.Application.Games;
using SaveVault.Domain.Games;
using SaveVault.Infrastructure.Games;
using SaveVault.Infrastructure.Games.Launchers;
using SaveVault.Infrastructure.Games.Manifests;

namespace SaveVault.Infrastructure.Tests;

/// <summary>
/// The whole scan on the fixtures: every launcher, the hand-written manifest, the real globber, and a Linux host whose
/// games run natively, in Proton (Steam, Heroic) and in Wine (Lutris).
/// </summary>
public sealed class GameScanTests : IDisposable
{
    private readonly Fixture _fixture = new();

    [Fact]
    public async Task Finds_each_launchers_games_and_their_saves()
    {
        LauncherDetectorTests.CreateLutrisDatabase(_fixture["lutris/data/pga.db"],
            ("Ember Saga", "ember-saga", "", "ember-saga-1700000000", 1));
        Directory.CreateDirectory(_fixture["home/.config/brass-orchard"]);
        await File.WriteAllTextAsync(_fixture["home/.config/brass-orchard/slot1.json"], "{}",
            TestContext.Current.CancellationToken);
        Directory.CreateDirectory(_fixture["home/.oldfriend"]);
        await File.WriteAllTextAsync(_fixture["home/.oldfriend/save1.dat"], "old", TestContext.Current.CancellationToken);

        var result = await Scanner().RunAsync(new ScanOptions(), TestContext.Current.CancellationToken);
        var games = result.Games.ToDictionary(g => g.Title);

        Assert.Empty(result.Problems);
        Assert.Equal(7, result.ManifestGames);
        Assert.Equal(_fixture["steam/steamapps/compatdata/4242/pfx/drive_c/users/steamuser/AppData/Roaming/HollowDepths"],
            Assert.Single(games["Hollow Depths"].Locations).Path);
        Assert.Equal(_fixture["steam/userdata/123456/4243/remote"], Assert.Single(games["Lantern Keep"].Locations).Path);
        Assert.Equal(_fixture["heroic/prefixes/Tide Tales/pfx/drive_c/users/steamuser/Documents/TideTales"],
            Assert.Single(games["Tide Tales"].Locations).Path);
        Assert.Equal(_fixture["home/.config/brass-orchard/slot1.json"], Assert.Single(games["Brass Orchard"].Locations).Path);
        Assert.Equal(_fixture["lutris/prefix/drive_c/users/player/AppData/Local/Ember Saga"],
            Assert.Single(games["Ember Saga"].Locations).Path);
        Assert.False(games["Skyward Run"].HasSaves);
        Assert.Equal("Epic Games", games["Skyward Run"].Installation!.Launcher);

        var oldFriend = games["Old Friend"];
        Assert.Null(oldFriend.Installation);
        Assert.Equal(_fixture["home/.oldfriend/save1.dat"], Assert.Single(oldFriend.Locations).Path);
    }

    [Fact]
    public async Task Installed_only_leaves_out_games_that_are_gone()
    {
        Directory.CreateDirectory(_fixture["home/.oldfriend"]);
        await File.WriteAllTextAsync(_fixture["home/.oldfriend/save1.dat"], "old", TestContext.Current.CancellationToken);

        var result = await Scanner().RunAsync(new ScanOptions(IncludeUninstalled: false),
            TestContext.Current.CancellationToken);

        Assert.DoesNotContain(result.Games, g => g.Title == "Old Friend");
    }

    [Fact]
    public async Task A_custom_game_replaces_the_manifest_entry_of_the_same_title()
    {
        await File.WriteAllTextAsync(_fixture["custom-games.yaml"], """
            Hollow Depths:
              files:
                "<base>/*.exe":
                  tags: [save]
            My Homebrew:
              files:
                "<home>/homebrew":
                  tags: [save]
            """, TestContext.Current.CancellationToken);

        Directory.CreateDirectory(_fixture["home/homebrew"]);

        var result = await Scanner().RunAsync(new ScanOptions(), TestContext.Current.CancellationToken);
        var games = result.Games.ToDictionary(g => g.Title);

        Assert.Equal(_fixture["steam/steamapps/common/Hollow Depths/HollowDepths.exe"],
            Assert.Single(games["Hollow Depths"].Locations).Path);
        Assert.Equal("Steam", games["Hollow Depths"].Installation!.Launcher);
        Assert.Null(games["My Homebrew"].Installation);
        Assert.Equal(_fixture["home/homebrew"], Assert.Single(games["My Homebrew"].Locations).Path);
    }

    [Fact]
    public async Task A_broken_launcher_file_is_reported_and_the_others_still_scan()
    {
        await File.WriteAllTextAsync(_fixture["heroic/gog_store/installed.json"], "{ broken",
            TestContext.Current.CancellationToken);

        var result = await Scanner().RunAsync(new ScanOptions(), TestContext.Current.CancellationToken);

        Assert.StartsWith("Heroic: ", Assert.Single(result.Problems), StringComparison.Ordinal);
        Assert.Contains(result.Games, g => g.Title == "Hollow Depths");
    }

    private ScanGames Scanner()
    {
        var locations = new LauncherLocations(
            SteamRoots: [_fixture["steam"]],
            EpicManifestFolders: [_fixture["epic/manifests"]],
            HeroicConfigFolders: [_fixture["heroic"]],
            LegendaryConfigFolders: [],
            LutrisDataFolders: [_fixture["lutris/data"]],
            LutrisConfigFolders: []);
        var host = new SystemFolders(HostOs.Linux, _fixture["home"], "player",
            XdgData: _fixture["home/.local/share"], XdgConfig: _fixture["home/.config"]);
        return new ScanGames(
            [
                new SteamDetector(locations), new EpicDetector(locations), new HeroicDetector(locations),
                new LutrisDetector(locations),
            ],
            new FixtureManifest(),
            new CustomGameFile(_fixture["custom-games.yaml"]),
            new FileSystemGlobber(),
            new SavePathResolver(host),
            NullLogger<ScanGames>.Instance);
    }

    public void Dispose() => _fixture.Dispose();

    private sealed class FixtureManifest : IManifestSource
    {
        public Task<Manifest> GetAsync(bool refresh, CancellationToken cancellationToken)
        {
            using var reader = new StreamReader(Path.Combine(AppContext.BaseDirectory, "Fixtures", "manifest",
                "manifest.yaml"));
            return Task.FromResult(new Manifest(ManifestParser.Parse(reader)));
        }
    }
}
