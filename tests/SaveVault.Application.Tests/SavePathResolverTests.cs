using SaveVault.Application.Games;
using SaveVault.Domain.Games;

namespace SaveVault.Application.Tests;

public sealed class SavePathResolverTests
{
    private static readonly SystemFolders Windows = new(HostOs.Windows, "C:/Users/ana", "ana",
        WinAppData: "C:/Users/ana/AppData/Roaming", WinLocalAppData: "C:/Users/ana/AppData/Local",
        WinDocuments: "C:/Users/ana/Documents", WinDir: "C:/Windows");

    private static readonly SystemFolders Linux = new(HostOs.Linux, "/home/ana", "ana",
        XdgData: "/home/ana/.local/share", XdgConfig: "/home/ana/.config");

    private static readonly InstalledGame SteamOnLinux = new("Hollow Depths", Store.Steam, "Steam", "4242",
        "/games/steamapps/common/Hollow Depths", "/home/ana/.steam/steam",
        "/games/steamapps/compatdata/4242/pfx");

    private static ManifestGame Game(params ManifestPath[] files) => new("Hollow Depths", files, [], [4242], []);

    private static ManifestPath Rule(string pattern, HostOs? os = null, Store? store = null,
        SaveKind kind = SaveKind.Save) =>
        new(pattern, [kind], os is null && store is null ? [] : [new ManifestCondition(os, store)]);

    private static string[] Resolve(SystemFolders host, ManifestGame game, InstalledGame? install) =>
        [.. new SavePathResolver(host).Resolve(game, install).Select(p => p.Pattern)];

    [Fact]
    public void Placeholders_are_filled_in_for_the_installed_game()
    {
        var install = SteamOnLinux with { WinePrefix = null };
        var game = Game(Rule("<base>/saves"), Rule("<root>/userdata/<storeUserId>/<storeGameId>/remote"),
            Rule("<xdgConfig>/<game>/cfg"));

        Assert.Equal(
        [
            "/games/steamapps/common/Hollow Depths/saves",
            "/home/ana/.steam/steam/userdata/*/4242/remote",
            "/home/ana/.config/Hollow Depths/cfg",
        ], Resolve(Linux, game, install));
    }

    [Fact]
    public void Windows_rules_of_a_proton_game_resolve_inside_its_prefix()
    {
        var game = Game(Rule("<winAppData>/HollowDepths", HostOs.Windows), Rule("<home>/.hollow", HostOs.Linux),
            Rule("<winDocuments>/My Games/<game>"));

        Assert.Equal(
        [
            "/games/steamapps/compatdata/4242/pfx/drive_c/users/steamuser/AppData/Roaming/HollowDepths",
            "/home/ana/.hollow",
            "/games/steamapps/compatdata/4242/pfx/drive_c/users/steamuser/Documents/My Games/Hollow Depths",
        ], Resolve(Linux, game, SteamOnLinux));
    }

    [Fact]
    public void A_wine_prefix_uses_the_os_user_and_drive_c()
    {
        var install = new InstalledGame("Ember", Store.Other, "Lutris", "ember", "/wine/ember", null, "/wine/ember");
        var game = Game(Rule("<winLocalAppData>/Ember"), Rule("C:/ProgramData/Ember"), Rule("D:/Ember"));

        Assert.Equal(["/wine/ember/drive_c/users/ana/AppData/Local/Ember", "/wine/ember/drive_c/ProgramData/Ember"],
            Resolve(Linux, game, install));
    }

    [Fact]
    public void Rules_for_another_os_or_store_are_skipped()
    {
        var install = new InstalledGame("Hollow Depths", Store.Gog, "GOG", "1", "D:/Games/Hollow Depths", "D:/Games");
        var game = Game(Rule("<winAppData>/a", HostOs.Windows, Store.Gog), Rule("<winAppData>/b", HostOs.Windows,
                Store.Steam), Rule("<home>/c", HostOs.Linux), Rule("<home>/d"),
            new ManifestPath("<home>/e", [], [new ManifestCondition(null, null, UnknownValue: true)]));

        Assert.Equal(["C:/Users/ana/AppData/Roaming/a", "C:/Users/ana/d"], Resolve(Windows, game, install));
    }

    [Fact]
    public void Paths_that_need_a_missing_folder_or_install_are_skipped()
    {
        var game = Game(Rule("<base>/saves"), Rule("<winAppData>/x"), Rule("<future>/x"), Rule("relative/x"),
            Rule("<home>/kept"));

        Assert.Equal(["/home/ana/kept"], Resolve(Linux, game, install: null));
    }

    [Fact]
    public void Values_with_glob_characters_stay_literal()
    {
        var install = new InstalledGame("Odd", Store.Other, "Lutris", null, "/games/Odd [Remaster] *1?");
        var patterns = Resolve(Linux, Game(Rule("<base>/*.sav")), install);

        Assert.Equal(["/games/Odd [[]Remaster[]] [*]1[?]/*.sav"], patterns);
    }

    [Fact]
    public void A_rule_without_tags_counts_as_a_save_and_config_stays_config()
    {
        var game = Game(new ManifestPath("<home>/a", [], []), Rule("<home>/b", kind: SaveKind.Config));

        var kinds = new SavePathResolver(Linux).Resolve(game, null).Select(p => p.Kind);

        Assert.Equal([SaveKind.Save, SaveKind.Config], kinds);
    }
}

public sealed class ManifestTests
{
    private static readonly Manifest Data = new(
    [
        new ManifestGame("DOOM Eternal", [], ["DOOMEternal"], [782330], []),
        new ManifestGame("Brass Orchard", [], [], [], [1207658924], LutrisSlug: "brass-orchard"),
        new ManifestGame("Brass Orchard Alias", [], [], [], [], AliasOf: "Brass Orchard"),
    ]);

    [Theory]
    [InlineData(Store.Steam, "Steam", "782330", "/x/whatever", "Anything", "DOOM Eternal")]
    [InlineData(Store.Gog, "GOG", "1207658924", "/x/whatever", "Anything", "Brass Orchard")]
    [InlineData(Store.Other, "Lutris", "brass-orchard", "/x/whatever", "Anything", "Brass Orchard")]
    [InlineData(Store.Epic, "Heroic", "Falcon", "/x/doometernal", "Anything", "DOOM Eternal")]
    [InlineData(Store.Epic, "Epic Games", "Falcon", "/x/whatever", "Doom Eternal™", "DOOM Eternal")]
    [InlineData(Store.Steam, "Steam", "1", "/x/whatever", "Unknown", null)]
    public void Finds_by_store_id_then_folder_then_title(Store store, string launcher, string id, string dir,
        string title, string? expected)
    {
        var found = Data.Find(new InstalledGame(title, store, launcher, id, dir));

        Assert.Equal(expected, found?.Title);
    }

    [Fact]
    public void Aliases_are_left_out() => Assert.Equal(2, Data.Games.Count);
}
