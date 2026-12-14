using FsCheck;
using FsCheck.Fluent;

namespace SaveVault.Storage.Tests;

/// <summary>FsCheck generators for folders of save files.</summary>
internal static class Generators
{
    private static readonly string[] Names = ["save", "slot1", "slot2", "profile", "world", "config", "a", "b", "Ünïcode", "with space"];
    private static readonly string[] Folders = ["", "", "", "sub/", "sub/deeper/", "Profiles/1/"];

    /// <summary>File contents: often small, sometimes several chunks long; random or save-like.</summary>
    public static Gen<byte[]> Content =>
        from size in Gen.Frequency(
            (3, Gen.Choose(0, 64)),
            (4, Gen.Choose(65, 4000)),
            (2, Gen.Choose(4001, 40_000)))
        from seed in Gen.Choose(0, int.MaxValue - 1)
        from kind in Gen.Elements(true, false)
        select kind ? Data.Random(size, seed) : Data.SaveLike(size, seed);

    public static Gen<string> RelativePath =>
        from folder in Gen.Elements(Folders)
        from name in Gen.Elements(Names)
        from extension in Gen.Elements(".sav", ".dat", "")
        select folder + name + extension;

    /// <summary>A folder of files; paths that would be both a file and a folder are dropped.</summary>
    public static Gen<Dictionary<string, byte[]>> Tree =>
        from entries in Gen.ListOf(Gen.Zip(RelativePath, Content)).Select(l => l.Take(12).ToList())
        select Clean(entries);

    public static Arbitrary<Dictionary<string, byte[]>> TreeArb => Arb.From(Tree);

    private static Dictionary<string, byte[]> Clean(IEnumerable<(string Path, byte[] Bytes)> entries)
    {
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var (path, bytes) in entries)
        {
            files[path] = bytes;
        }

        // On a case-insensitive or a POSIX file system, "sub" cannot be a file and a folder at once.
        var folders = files.Keys.SelectMany(Prefixes).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return files.Where(f => !folders.Contains(f.Key)).ToDictionary(f => f.Key, f => f.Value, StringComparer.Ordinal);
    }

    private static IEnumerable<string> Prefixes(string path)
    {
        var parts = path.Split('/');
        for (var i = 1; i < parts.Length; i++)
        {
            yield return string.Join('/', parts.Take(i));
        }
    }
}
