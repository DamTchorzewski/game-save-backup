using System.Xml.Linq;

using SaveVault.Application.Games;
using SaveVault.Domain.Games;

namespace SaveVault.Infrastructure.Games.Launchers;

/// <summary>
/// The EA app on Windows: games install into library folders (<c>Program Files\EA Games</c> and the download folder
/// set in the app), each with an <c>__Installer\installerdata.xml</c> that names the game and its content ids.
/// </summary>
public sealed class EaDetector(LauncherLocations locations) : ILauncherDetector
{
    public string Name => "EA app";

    public Task<IReadOnlyList<InstalledGame>> DetectAsync(CancellationToken cancellationToken)
    {
        var games = new List<InstalledGame>();
        foreach (var library in locations.EaLibraries)
        {
            foreach (var folder in Directory.EnumerateDirectories(library))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var installer = Path.Combine(folder, "__Installer", "installerdata.xml");
                if (!File.Exists(installer))
                {
                    continue;
                }

                var (title, contentId) = Read(installer);
                var install = PathText.Normalize(folder);
                games.Add(new InstalledGame(title ?? Path.GetFileName(folder), Store.Ea, Name, contentId, install,
                    Root: PathText.Normalize(library)));
            }
        }

        return Task.FromResult<IReadOnlyList<InstalledGame>>(games);
    }

    /// <summary>The English title and the first content id; both optional.</summary>
    internal static (string? Title, string? ContentId) Read(string path)
    {
        try
        {
            var document = XDocument.Load(path);
            var titles = document.Descendants().Where(e => e.Name.LocalName == "gameTitle").ToList();
            var title = titles.FirstOrDefault(t => (string?)t.Attribute("locale") == "en_US") ?? titles.FirstOrDefault();
            var content = document.Descendants().FirstOrDefault(e => e.Name.LocalName == "contentID");
            return (Clean(title?.Value), Clean(content?.Value));
        }
        catch (Exception ex) when (ex is System.Xml.XmlException or IOException or UnauthorizedAccessException)
        {
            return (null, null);
        }
    }

    /// <summary>Download folders the user set in the EA app (<c>user.downloadinplacedir</c> in its user_*.ini).</summary>
    internal static IEnumerable<string> DownloadFolders(string settingsFolder)
    {
        if (!Directory.Exists(settingsFolder))
        {
            yield break;
        }

        foreach (var file in Directory.EnumerateFiles(settingsFolder, "user_*.ini"))
        {
            foreach (var line in File.ReadLines(file))
            {
                const string Prefix = "user.downloadinplacedir=";
                if (line.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase) && line.Length > Prefix.Length)
                {
                    yield return line[Prefix.Length..].Trim();
                }
            }
        }
    }

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
