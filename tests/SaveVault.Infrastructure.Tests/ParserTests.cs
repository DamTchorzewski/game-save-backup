using SaveVault.Application.Games;
using SaveVault.Domain.Games;
using SaveVault.Infrastructure.Games.Launchers;
using SaveVault.Infrastructure.Games.Manifests;

namespace SaveVault.Infrastructure.Tests;

public sealed class VdfTests
{
    [Fact]
    public void Reads_nested_blocks_escapes_and_comments()
    {
        var node = VdfNode.Parse("""
            // written by Steam
            "LibraryFolders"
            {
                "1"   "D:\\SteamLibrary"
                "inner" { "Key" "a \"quoted\" value" }
                [$WIN32] bare value
            }
            """);

        var folders = node["libraryfolders"]!;
        Assert.Equal(@"D:\SteamLibrary", folders.Get("1"));
        Assert.Equal("a \"quoted\" value", folders["INNER"]!.Get("key"));
        Assert.Equal("value", folders.Get("bare"));
    }

    [Theory]
    [InlineData("\"a\" {")]
    [InlineData("\"a\" \"unterminated")]
    [InlineData("\"a\"")]
    [InlineData("}")]
    public void Rejects_broken_text(string text) => Assert.Throws<FormatException>(() => VdfNode.Parse(text));
}

public sealed class ManifestParserTests
{
    private static IReadOnlyList<ManifestGame> Fixture()
    {
        using var reader = new StreamReader(Path.Combine(AppContext.BaseDirectory, "Fixtures", "manifest",
            "manifest.yaml"));
        return ManifestParser.Parse(reader);
    }

    [Fact]
    public void Reads_paths_tags_conditions_and_ids()
    {
        var games = Fixture().ToDictionary(g => g.Title);

        var hollow = games["Hollow Depths"];
        Assert.Equal([4242L], hollow.SteamIds);
        Assert.Equal(["Hollow Depths"], hollow.InstallDirs);
        var save = hollow.Files[0];
        Assert.Equal("<winAppData>/HollowDepths", save.Pattern);
        Assert.Equal([SaveKind.Save], save.Kinds);
        Assert.Equal([new ManifestCondition(HostOs.Windows, null)], save.When);
        Assert.Equal([SaveKind.Config], hollow.Files[1].Kinds);

        Assert.Equal([4243L, 4244L], games["Lantern Keep"].SteamIds);
        Assert.Equal([1207658924L], games["Brass Orchard"].GogIds);
        Assert.Equal("ember-saga", games["Ember Saga"].LutrisSlug);
        Assert.Equal([new ManifestCondition(HostOs.Windows, Store.Epic)], games["Tide Tales"].Files[0].When);
    }

    [Fact]
    public void Unknown_values_and_fields_do_not_fail_the_file()
    {
        var games = Fixture().ToDictionary(g => g.Title);

        Assert.True(games["Old Friend"].Files[1].When[0].UnknownValue);
        Assert.True(games["Lantern Keep"].Files[1].When[0].UnknownValue);
        Assert.Equal("Old Friend", games["Old Friend Alias"].AliasOf);
        Assert.Empty(games["Old Friend"].Files[0].Kinds.Except([SaveKind.Save]));
    }

    [Fact]
    public void An_alias_is_not_a_game_of_its_own()
    {
        var manifest = new Manifest(Fixture());

        Assert.DoesNotContain(manifest.Games, g => g.Title == "Old Friend Alias");
    }

    [Theory]
    [InlineData("")]
    [InlineData("~\n")]
    [InlineData("# only a comment\n")]
    public void An_empty_file_has_no_games(string text) =>
        Assert.Empty(ManifestParser.Parse(new StringReader(text)));

    [Theory]
    [InlineData("- a\n- b\n")]
    [InlineData("Game: [unclosed\n")]
    public void Text_that_is_not_a_manifest_is_rejected(string text) =>
        Assert.Throws<InvalidDataException>(() => ManifestParser.Parse(new StringReader(text)));
}
