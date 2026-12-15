using SaveVault.Domain.Games;

namespace SaveVault.Application.Games;

/// <summary>The kinds of art a game has: a portrait cover, a wide hero, a transparent logo, a small icon.</summary>
public enum ArtKind
{
    Cover,
    Hero,
    Logo,
    Icon,
}

/// <summary>Cached image files of a game (PNG or JPEG); null where nothing was found. The UI draws a placeholder then.</summary>
public sealed record GameArtwork(string? Cover, string? Hero, string? Logo, string? Icon)
{
    public static readonly GameArtwork None = new(null, null, null, null);

    public string? Of(ArtKind kind) => kind switch
    {
        ArtKind.Cover => Cover,
        ArtKind.Hero => Hero,
        ArtKind.Logo => Logo,
        _ => Icon,
    };
}

/// <summary>An image the user can pick in "Change cover": from SteamGridDB, or the art found automatically.</summary>
public sealed record ArtChoice(string Url, string Thumbnail, string Source);

/// <summary>
/// Game art from the user's launchers and, when allowed, from the network (docs/game-art.md, ADR 0011). Every image is
/// resized and cached; nothing is downloaded unless the user turned on art downloads.
/// </summary>
public interface IGameArt
{
    Task<GameArtwork> GetAsync(DetectedGame game, CancellationToken cancellationToken);

    /// <summary>Images the user can choose from (needs a SteamGridDB key); empty when there are none.</summary>
    Task<IReadOnlyList<ArtChoice>> ChoicesAsync(DetectedGame game, ArtKind kind, CancellationToken cancellationToken);

    /// <summary>Uses an image the user chose: a choice's URL, or a local file. It is kept until reset.</summary>
    Task SetAsync(DetectedGame game, ArtKind kind, string urlOrFile, CancellationToken cancellationToken);

    /// <summary>A small preview of a choice's thumbnail (PNG); null when it cannot be fetched.</summary>
    Task<byte[]?> PreviewAsync(string url, CancellationToken cancellationToken);

    /// <summary>Forgets the user's choice of this kind; the automatic art comes back.</summary>
    Task ResetAsync(DetectedGame game, ArtKind kind, CancellationToken cancellationToken);
}
