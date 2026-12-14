using SaveVault.Application.Games;

namespace SaveVault.Infrastructure.Games.Manifests;

/// <summary>
/// The user's own games: <c>custom-games.yaml</c> in the data folder, written in the manifest's format, so a rule that
/// works there can be sent upstream to the Ludusavi manifest unchanged. A custom entry replaces the manifest's entry of
/// the same title.
/// </summary>
public sealed class CustomGameFile(string file) : ICustomGameSource
{
    public string File { get; } = file;

    public Task<IReadOnlyList<ManifestGame>> GetAsync(CancellationToken cancellationToken)
    {
        if (!System.IO.File.Exists(File))
        {
            return Task.FromResult<IReadOnlyList<ManifestGame>>([]);
        }

        using var reader = new StreamReader(File);
        return Task.FromResult(ManifestParser.Parse(reader));
    }
}
