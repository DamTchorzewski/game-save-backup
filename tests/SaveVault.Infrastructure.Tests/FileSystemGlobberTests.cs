using FsCheck;
using FsCheck.Fluent;

using SaveVault.Application.Games;
using SaveVault.Infrastructure.Games;

namespace SaveVault.Infrastructure.Tests;

public sealed class FileSystemGlobberTests : IDisposable
{
    private readonly string _root =
        PathText.Normalize(Path.Combine(Path.GetTempPath(), "savevault-tests", Guid.NewGuid().ToString("N")));

    private readonly FileSystemGlobber _globber = new();

    /// <summary>Names made mostly of the characters a glob treats specially.</summary>
    private static readonly Gen<char[]> NameChars =
        Gen.ArrayOf(Gen.Elements('[', ']', '*', '?', '!', '-', '^', '.', ' ', 'a', 'Z', '0', '\u00e9', '{', '}'));

    public FileSystemGlobberTests()
    {
        foreach (var file in new[]
                 {
                     "Saves/save0.dat", "Saves/save1.dat", "Saves/saveX.dat", "Saves/notes.txt",
                     "Deep/a/b/c/profile.sav", "Brackets [EU]/slot.sav", "Other/x.sav",
                 })
        {
            var path = Path.Combine(_root, file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, file);
        }
    }

    private string[] Expand(string relative) =>
        [.. _globber.Expand(SavePathResolver.Escape(_root) + "/" + relative).Select(m => m.Path[(_root.Length + 1)..])
            .Order(StringComparer.Ordinal)];

    [Fact]
    public void Star_question_mark_and_classes_match_within_a_segment()
    {
        Assert.Equal(["Saves/save0.dat", "Saves/save1.dat", "Saves/saveX.dat"], Expand("Saves/save*.dat"));
        Assert.Equal(["Saves/save0.dat", "Saves/save1.dat"], Expand("Saves/save[0-9].dat"));
        Assert.Equal(["Saves/saveX.dat"], Expand("Saves/save[!0-9].dat"));
        Assert.Equal(["Saves/save0.dat", "Saves/save1.dat", "Saves/saveX.dat"], Expand("Saves/save?.dat"));
    }

    [Fact]
    public void Double_star_matches_any_depth()
    {
        Assert.Equal(["Deep/a/b/c/profile.sav"], Expand("Deep/**/profile.sav"));
        Assert.Equal(["Brackets [EU]/slot.sav", "Deep/a/b/c/profile.sav", "Other/x.sav"], Expand("**/*.sav"));
    }

    [Fact]
    public void Names_match_without_case_on_every_os()
    {
        Assert.Equal(["Saves"], Expand("saves"));
        Assert.Equal(["Saves/notes.txt"], Expand("SAVES/NOTES.TXT"));
    }

    [Fact]
    public void Escaped_brackets_are_literal()
    {
        Assert.Equal(["Brackets [EU]/slot.sav"], Expand(SavePathResolver.Escape("Brackets [EU]") + "/slot.sav"));
        Assert.Empty(Expand("Brackets [EU]/slot.sav"));
    }

    [Fact]
    public void Folders_are_matches_too_and_missing_paths_match_nothing()
    {
        var match = Assert.Single(_globber.Expand(SavePathResolver.Escape(_root) + "/Deep/a"));
        Assert.True(match.IsDirectory);
        Assert.Empty(Expand("Missing/**/*.sav"));
        Assert.Empty(_globber.Expand("relative/path"));
        Assert.Empty(Expand("Saves/bad\0name"));
        if (OperatingSystem.IsWindows())
        {
            Assert.Empty(Expand("Saves/C:/Windows"));
        }
    }

    [Fact]
    public void A_folder_listing_is_reused_for_a_short_while()
    {
        var time = new Microsoft.Extensions.Time.Testing.FakeTimeProvider();
        var globber = new FileSystemGlobber(time);
        var pattern = SavePathResolver.Escape(_root) + "/Other/*.sav";
        Assert.Single(globber.Expand(pattern));

        File.WriteAllText(Path.Combine(_root, "Other", "y.sav"), "y");
        Assert.Single(globber.Expand(pattern));

        time.Advance(FileSystemGlobber.ListingLifetime);
        Assert.Equal(2, globber.Expand(pattern).Count);
    }

    [Fact]
    public void An_escaped_name_is_always_read_back_as_itself() =>
        Prop.ForAll(Arb.From(NameChars.Select(chars => new string(chars))), text =>
        {
            if (text.Length == 0 || text == ".")
            {
                return true;
            }

            var segment = FileSystemGlobber.Segment.Parse(SavePathResolver.Escape(text)!);
            return segment.Literal == text;
        }).QuickCheckThrowOnFailure();

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}
