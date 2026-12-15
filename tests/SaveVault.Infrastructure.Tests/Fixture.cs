using SaveVault.Application.Games;

namespace SaveVault.Infrastructure.Tests;

/// <summary>
/// A copy of the fixture folders in a fresh temporary folder, with <c>{{root}}</c> in the launcher files replaced by
/// that folder, so the detectors read absolute paths that exist. Paths use '/', which Windows accepts too.
/// </summary>
internal sealed class Fixture : IDisposable
{
    private static readonly HashSet<string> TextFiles = [".vdf", ".acf", ".item", ".json", ".yml", ".yaml"];

    public Fixture()
    {
        Root = PathText.Normalize(Path.Combine(Path.GetTempPath(), "savevault-tests", Guid.NewGuid().ToString("N")));
        var source = Path.Combine(AppContext.BaseDirectory, "Fixtures");
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(Root, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            if (TextFiles.Contains(Path.GetExtension(file)))
            {
                File.WriteAllText(target, File.ReadAllText(file).Replace("{{root}}", Root, StringComparison.Ordinal));
            }
            else
            {
                File.Copy(file, target);
            }
        }
    }

    public string Root { get; }

    public string this[string relative] => PathText.Join(Root, relative);

    public void Dispose()
    {
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
