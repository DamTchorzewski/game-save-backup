using System.Text;
using System.Xml.Linq;

using SaveVault.Application.Games;
using SaveVault.Domain.Games;

namespace SaveVault.Infrastructure.Games.Launchers;

/// <summary>
/// The Xbox app / Game Pass on Windows: each drive with games has a <c>.GamingRoot</c> file naming its library folders
/// (default <c>XboxGames</c>); each game folder has <c>Content\MicrosoftGame.config</c> with its name and package.
/// Many of these games keep saves in containers of the Xbox app, which are backed up as files but not opened
/// (docs/game-detection.md).
/// </summary>
public sealed class XboxDetector(LauncherLocations locations) : ILauncherDetector
{
    public string Name => "Xbox";

    public Task<IReadOnlyList<InstalledGame>> DetectAsync(CancellationToken cancellationToken)
    {
        var games = new List<InstalledGame>();
        foreach (var library in locations.XboxLibraries)
        {
            foreach (var folder in Directory.EnumerateDirectories(library))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var config = Path.Combine(folder, "Content", "MicrosoftGame.config");
                if (!File.Exists(config))
                {
                    continue;
                }

                var (title, package) = Read(config);
                games.Add(new InstalledGame(title ?? Path.GetFileName(folder), Store.Microsoft, Name, package,
                    PathText.Normalize(folder), Root: PathText.Normalize(library)));
            }
        }

        return Task.FromResult<IReadOnlyList<InstalledGame>>(games);
    }

    internal static (string? Title, string? Package) Read(string path)
    {
        try
        {
            var document = XDocument.Load(path);
            var visuals = document.Descendants().FirstOrDefault(e => e.Name.LocalName == "ShellVisuals");
            var identity = document.Descendants().FirstOrDefault(e => e.Name.LocalName == "Identity");
            var title = (string?)visuals?.Attribute("DefaultDisplayName");
            return (string.IsNullOrWhiteSpace(title) || title.StartsWith("ms-resource:", StringComparison.Ordinal) ? null : title,
                (string?)identity?.Attribute("Name"));
        }
        catch (Exception ex) when (ex is System.Xml.XmlException or IOException or UnauthorizedAccessException)
        {
            return (null, null);
        }
    }

    /// <summary>The library folders listed in the <c>.GamingRoot</c> file at the root of each fixed drive.</summary>
    internal static IEnumerable<string> LibraryFolders()
    {
        foreach (var drive in DriveInfo.GetDrives().Where(d => d is { DriveType: DriveType.Fixed, IsReady: true }))
        {
            var file = Path.Combine(drive.RootDirectory.FullName, ".GamingRoot");
            if (!File.Exists(file))
            {
                continue;
            }

            byte[] bytes;
            try
            {
                bytes = File.ReadAllBytes(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var folder in ParseGamingRoot(bytes))
            {
                yield return Path.Combine(drive.RootDirectory.FullName, folder);
            }
        }
    }

    /// <summary><c>"RGBX"</c>, a 32-bit count, then that many NUL-terminated UTF-16 paths relative to the drive.</summary>
    internal static IReadOnlyList<string> ParseGamingRoot(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 8 || !bytes[..4].SequenceEqual("RGBX"u8))
        {
            return [];
        }

        var count = BitConverter.ToInt32(bytes.Slice(4, 4));
        var text = Encoding.Unicode.GetString(bytes[8..]);
        return [.. text.Split('\0', StringSplitOptions.RemoveEmptyEntries).Take(Math.Max(0, count)).Select(p => p.TrimStart('\\', '/'))];
    }
}
