using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

using SaveVault.Application.Games;
using SaveVault.Application.Saves;
using SaveVault.Domain.Games;
using SaveVault.Infrastructure.Games.Launchers;
using SaveVault.Infrastructure.Platform;

using SkiaSharp;

namespace SaveVault.Infrastructure.Art;

/// <summary>What the art service may do; read from the settings each time.</summary>
/// <param name="Download">Art may be downloaded (Steam CDN, launcher URLs, SteamGridDB); off: local files only.</param>
/// <param name="SteamGridDbKey">The user's own SteamGridDB API key; null: SteamGridDB is not used.</param>
public sealed record ArtSettings(bool Download, string? SteamGridDbKey);

/// <summary>
/// Game art (docs/game-art.md, ADR 0011). Each kind is looked for in this order: the user's choice; the launchers'
/// own files (Steam library cache, Lutris, GOG Galaxy); then, when downloads are on, the URLs Heroic knows, the Steam
/// CDN by app id and SteamGridDB with the user's key; for the icon, the game's executable. Every image is decoded,
/// resized and re-encoded before it is cached, so a broken or huge download never reaches the UI.
/// </summary>
public sealed partial class GameArtService(
    AppPaths paths,
    LauncherLocations locations,
    HttpClient http,
    Func<ArtSettings> settings,
    TimeProvider time,
    ILogger<GameArtService> logger) : IGameArt, IDisposable
{
    internal const string SteamCdn = "https://cdn.cloudflare.steamstatic.com/steam/apps/";
    internal const string SteamGridDb = "https://www.steamgriddb.com/api/v2/";
    private const int MaxDownloadBytes = 12 * 1024 * 1024;
    private static readonly TimeSpan RetryMisses = TimeSpan.FromDays(7);

    private static readonly ArtKind[] Kinds = [ArtKind.Cover, ArtKind.Hero, ArtKind.Logo, ArtKind.Icon];

    private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _downloads = new(4);

    public async Task<GameArtwork> GetAsync(DetectedGame game, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(game);
        var key = FolderOf(game);
        var gate = _locks.GetOrAdd(key, _ => new SemaphoreSlim(1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var state = ArtState.Load(StatePath(key));
            var options = settings();
            var found = new Dictionary<ArtKind, string?>();
            foreach (var kind in Kinds)
            {
                found[kind] = await FindAsync(game, key, kind, state, options, cancellationToken).ConfigureAwait(false);
            }

            state.Save(StatePath(key));
            return new GameArtwork(found[ArtKind.Cover], found[ArtKind.Hero], found[ArtKind.Logo], found[ArtKind.Icon]);
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<string?> FindAsync(DetectedGame game, string key, ArtKind kind, ArtState state,
        ArtSettings options, CancellationToken cancellationToken)
    {
        var chosen = ChosenPath(key, kind);
        if (File.Exists(chosen))
        {
            return chosen;
        }

        var cached = CachePath(key, kind);
        var record = state.Get(kind);
        if (record is { Found: true } && File.Exists(cached))
        {
            return cached;
        }

        // A miss is remembered for a week, unless downloads were off then and are on now.
        if (record is { Found: false } && time.GetUtcNow() - record.Checked < RetryMisses
                                       && (record.Downloads || !options.Download))
        {
            return null;
        }

        foreach (var (source, load) in Sources(game, kind, options))
        {
            byte[]? bytes;
            try
            {
                bytes = await load(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or HttpRequestException
                                           or TaskCanceledException or JsonException or SqliteException
                                           or InvalidDataException)
            {
                LogSourceFailed(logger, source, game.Title, ex);
                continue;
            }

            if (bytes is not null && Resize(bytes, kind) is { } image)
            {
                Write(cached, image);
                state.Set(kind, new ArtRecord(true, source, time.GetUtcNow(), options.Download));
                return cached;
            }
        }

        state.Set(kind, new ArtRecord(false, null, time.GetUtcNow(), options.Download));
        return null;
    }

    /// <summary>Where each kind can come from, in order; a source that has nothing returns null.</summary>
    private IEnumerable<(string Source, Func<CancellationToken, Task<byte[]?>> Load)> Sources(DetectedGame game,
        ArtKind kind, ArtSettings options)
    {
        var install = game.Installation;
        if (game.SteamId is { } steamId)
        {
            yield return ("steam-cache", _ => Task.FromResult(SteamCache(steamId, kind)));
        }

        if (install is { Launcher: "Lutris", StoreGameId: { } slug })
        {
            yield return ("lutris", _ => Task.FromResult(Lutris(slug, kind)));
        }

        if (install is { Store: Store.Gog, StoreGameId: { } gogId })
        {
            yield return ("gog-galaxy", _ => Task.FromResult(Galaxy(gogId, kind)));
        }

        if (kind == ArtKind.Icon && install is not null)
        {
            yield return ("exe", _ => Task.FromResult(
                ExeIcon.FindGameExecutable(install.InstallDir, game.Title) is { } exe ? ExeIcon.Extract(exe) : null));
        }

        if (!options.Download)
        {
            yield break;
        }

        if (install?.StoreGameId is { } appName && HeroicUrl(appName, kind) is { } heroicUrl)
        {
            yield return ("heroic", ct => DownloadAsync(heroicUrl, null, ct));
        }

        if (game.SteamId is { } id && kind != ArtKind.Icon)
        {
            var file = kind switch
            {
                ArtKind.Cover => "library_600x900_2x.jpg",
                ArtKind.Hero => "library_hero.jpg",
                _ => "logo.png",
            };
            yield return ("steam-cdn", ct => DownloadAsync($"{SteamCdn}{id}/{file}", null, ct));
            if (kind == ArtKind.Cover)
            {
                yield return ("steam-cdn", ct => DownloadAsync($"{SteamCdn}{id}/library_600x900.jpg", null, ct));
            }
        }

        if (options.SteamGridDbKey is { Length: > 0 } apiKey)
        {
            yield return ("steamgriddb", async ct =>
            {
                var choices = await SteamGridDbAsync(game, kind, apiKey, ct).ConfigureAwait(false);
                return choices.Count == 0 ? null : await DownloadAsync(choices[0].Url, null, ct).ConfigureAwait(false);
            }
            );
        }
    }

    public void Dispose()
    {
        _downloads.Dispose();
        foreach (var gate in _locks.Values)
        {
            gate.Dispose();
        }
    }

    // ---- local launcher files -----------------------------------------------------------------------------------

    /// <summary>Steam's own copies in <c>appcache/librarycache</c>: <c>&lt;id&gt;/…/name</c> (new) or <c>&lt;id&gt;_name</c> (old).</summary>
    internal byte[]? SteamCache(long appId, ArtKind kind)
    {
        string[] names = kind switch
        {
            ArtKind.Cover => ["library_600x900_2x.jpg", "library_600x900.jpg", "library_capsule.jpg"],
            ArtKind.Hero => ["library_hero.jpg", "library_hero_blur.jpg", "header.jpg"],
            ArtKind.Logo => ["logo.png"],
            _ => ["icon.jpg"],
        };
        foreach (var root in locations.SteamRoots)
        {
            var cache = Path.Combine(root, "appcache", "librarycache");
            var folder = Path.Combine(cache, appId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            foreach (var name in names)
            {
                var old = Path.Combine(cache, $"{appId}_{name}");
                if (File.Exists(old))
                {
                    return File.ReadAllBytes(old);
                }

                if (Directory.Exists(folder))
                {
                    var file = Directory.EnumerateFiles(folder, name, SearchOption.AllDirectories).FirstOrDefault();
                    if (file is not null)
                    {
                        return File.ReadAllBytes(file);
                    }
                }
            }

            // The icon is stored under a hash name next to the other files.
            if (kind == ArtKind.Icon && Directory.Exists(folder))
            {
                var icon = Directory.EnumerateFiles(folder, "*.jpg")
                    .FirstOrDefault(f => Path.GetFileNameWithoutExtension(f).Length == 40);
                if (icon is not null)
                {
                    return File.ReadAllBytes(icon);
                }
            }
        }

        return null;
    }

    /// <summary>Lutris: <c>coverart/&lt;slug&gt;.jpg</c> (portrait) and <c>banners/&lt;slug&gt;.jpg</c> (wide).</summary>
    internal byte[]? Lutris(string slug, ArtKind kind)
    {
        var folder = kind switch
        {
            ArtKind.Cover => "coverart",
            ArtKind.Hero => "banners",
            _ => null,
        };
        if (folder is null || slug.Contains('/', StringComparison.Ordinal) || slug.Contains('\\', StringComparison.Ordinal))
        {
            return null;
        }

        foreach (var data in locations.LutrisDataFolders)
        {
            var file = Path.Combine(data, folder, slug + ".jpg");
            if (File.Exists(file))
            {
                return File.ReadAllBytes(file);
            }
        }

        return null;
    }

    /// <summary>
    /// GOG Galaxy: <c>storage/galaxy-2.0.db</c> names the images it cached for a release key (<c>gog_&lt;id&gt;</c>);
    /// the files are somewhere under <c>webcache</c>.
    /// </summary>
    internal byte[]? Galaxy(string productId, ArtKind kind)
    {
        var type = kind switch
        {
            ArtKind.Cover => "verticalCover",
            ArtKind.Hero => "background",
            ArtKind.Logo => "logo",
            _ => "squareIcon",
        };
        foreach (var galaxy in locations.Galaxy)
        {
            var database = Path.Combine(galaxy, "storage", "galaxy-2.0.db");
            var webcache = Path.Combine(galaxy, "webcache");
            if (!File.Exists(database) || !Directory.Exists(webcache))
            {
                continue;
            }

            using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = database,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false,
            }.ToString());
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT r.filename FROM WebCacheResources r
                JOIN WebCache w ON w.id = r.webCacheId
                JOIN WebCacheResourceTypes t ON t.id = r.webCacheResourceTypeId
                WHERE w.releaseKey = $key AND t.type = $type
                """;
            command.Parameters.AddWithValue("$key", "gog_" + productId);
            command.Parameters.AddWithValue("$type", type);
            if (command.ExecuteScalar() is string name && name.IndexOfAny(['/', '\\']) < 0)
            {
                var file = Directory.EnumerateFiles(webcache, name, SearchOption.AllDirectories).FirstOrDefault();
                if (file is not null)
                {
                    return File.ReadAllBytes(file);
                }
            }
        }

        return null;
    }

    /// <summary>The art URL Heroic's library cache has for an app (Epic, GOG or Amazon through Heroic).</summary>
    internal string? HeroicUrl(string appName, ArtKind kind)
    {
        string[] fields = kind switch
        {
            ArtKind.Cover => ["art_square", "art_cover"],
            ArtKind.Hero => ["art_background", "art_cover"],
            ArtKind.Logo => ["art_logo"],
            _ => ["art_icon"],
        };
        foreach (var heroic in locations.HeroicConfigFolders)
        {
            var cache = Path.Combine(heroic, "store_cache");
            if (!Directory.Exists(cache))
            {
                continue;
            }

            foreach (var file in Directory.EnumerateFiles(cache, "*.json"))
            {
                var entry = FindApp(JsonNode.Parse(File.ReadAllText(file)), appName);
                foreach (var field in fields)
                {
                    if (entry?[field]?.GetValue<string>() is { } url
                        && url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                    {
                        return url;
                    }
                }
            }
        }

        return null;
    }

    private static JsonObject? FindApp(JsonNode? node, string appName)
    {
        switch (node)
        {
            case JsonObject obj:
                if (obj["app_name"] is JsonValue value && value.TryGetValue<string>(out var name) && name == appName)
                {
                    return obj;
                }

                foreach (var (_, child) in obj)
                {
                    if (FindApp(child, appName) is { } found)
                    {
                        return found;
                    }
                }

                return null;
            case JsonArray array:
                foreach (var child in array)
                {
                    if (FindApp(child, appName) is { } found)
                    {
                        return found;
                    }
                }

                return null;
            default:
                return null;
        }
    }

    // ---- network ------------------------------------------------------------------------------------------------

    private async Task<byte[]?> DownloadAsync(string url, string? bearer, CancellationToken cancellationToken)
    {
        if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        await _downloads.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            if (bearer is not null)
            {
                request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", bearer);
            }

            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > MaxDownloadBytes)
            {
                return null;
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var buffer = new MemoryStream();
            var chunk = new byte[81920];
            int read;
            while ((read = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
            {
                if (buffer.Length + read > MaxDownloadBytes)
                {
                    return null;
                }

                buffer.Write(chunk, 0, read);
            }

            return buffer.ToArray();
        }
        finally
        {
            _downloads.Release();
        }
    }

    public async Task<IReadOnlyList<ArtChoice>> ChoicesAsync(DetectedGame game, ArtKind kind,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(game);
        var options = settings();
        if (!options.Download || options.SteamGridDbKey is not { Length: > 0 } apiKey)
        {
            return [];
        }

        return await SteamGridDbAsync(game, kind, apiKey, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>SteamGridDB: the game by Steam id or by title, then its images of that kind, best rated first.</summary>
    private async Task<IReadOnlyList<ArtChoice>> SteamGridDbAsync(DetectedGame game, ArtKind kind, string apiKey,
        CancellationToken cancellationToken)
    {
        var lookup = game.SteamId is { } steamId
            ? $"games/steam/{steamId}"
            : $"search/autocomplete/{Uri.EscapeDataString(game.Title)}";
        var found = await ApiAsync(lookup, apiKey, cancellationToken).ConfigureAwait(false);
        var data = found?["data"];
        var id = (data is JsonArray list ? list.FirstOrDefault() : data)?["id"]?.GetValue<long>();
        if (id is null)
        {
            return [];
        }

        var path = kind switch
        {
            ArtKind.Cover => $"grids/game/{id}?dimensions=600x900",
            ArtKind.Hero => $"heroes/game/{id}",
            ArtKind.Logo => $"logos/game/{id}",
            _ => $"icons/game/{id}",
        };
        var images = await ApiAsync(path, apiKey, cancellationToken).ConfigureAwait(false);
        return
        [
            .. (images?["data"] as JsonArray ?? [])
                .OfType<JsonObject>()
                .Select(i => (Url: i["url"]?.GetValue<string>(), Thumb: i["thumb"]?.GetValue<string>()))
                .Where(i => i.Url is not null)
                .Take(24)
                .Select(i => new ArtChoice(i.Url!, i.Thumb ?? i.Url!, "SteamGridDB")),
        ];
    }

    private async Task<JsonNode?> ApiAsync(string path, string apiKey, CancellationToken cancellationToken)
    {
        var bytes = await DownloadAsync(SteamGridDb + path, apiKey, cancellationToken).ConfigureAwait(false);
        return bytes is null ? null : JsonNode.Parse(bytes);
    }

    // ---- the user's choice ----------------------------------------------------------------------------------------

    public async Task SetAsync(DetectedGame game, ArtKind kind, string urlOrFile, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(game);
        ArgumentException.ThrowIfNullOrEmpty(urlOrFile);
        var bytes = urlOrFile.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            ? await DownloadAsync(urlOrFile, null, cancellationToken).ConfigureAwait(false)
            : await File.ReadAllBytesAsync(urlOrFile, cancellationToken).ConfigureAwait(false);
        var image = bytes is null ? null : Resize(bytes, kind);
        if (image is null)
        {
            throw new InvalidDataException("That file is not an image SaveVault can read (PNG, JPEG, WebP, ICO).");
        }

        Write(ChosenPath(FolderOf(game), kind), image);
    }

    public async Task<byte[]?> PreviewAsync(string url, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(url);
        if (!settings().Download)
        {
            return null;
        }

        var bytes = await DownloadAsync(url, null, cancellationToken).ConfigureAwait(false);
        return bytes is null ? null : Resize(bytes, ArtKind.Logo);
    }

    public Task ResetAsync(DetectedGame game, ArtKind kind, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(game);
        File.Delete(ChosenPath(FolderOf(game), kind));
        return Task.CompletedTask;
    }

    // ---- images and files ---------------------------------------------------------------------------------------

    /// <summary>Decoded, scaled down to the size the UI shows and re-encoded; null when it is not an image.</summary>
    internal static byte[]? Resize(byte[] bytes, ArtKind kind)
    {
        // SKBitmap.Decode throws on data no codec knows; the codec says null instead.
        using var stream = new SKMemoryStream(bytes);
        using var codec = SKCodec.Create(stream);
        if (codec is null)
        {
            return null;
        }

        using var decoded = SKBitmap.Decode(codec);
        if (decoded is null || decoded.Width < 8 || decoded.Height < 8)
        {
            return null;
        }

        var (maxWidth, maxHeight) = kind switch
        {
            ArtKind.Cover => (400, 600),
            ArtKind.Hero => (1600, 700),
            ArtKind.Logo => (640, 320),
            _ => (128, 128),
        };
        var scale = Math.Min(1.0, Math.Min((double)maxWidth / decoded.Width, (double)maxHeight / decoded.Height));
        var width = Math.Max(1, (int)Math.Round(decoded.Width * scale));
        var height = Math.Max(1, (int)Math.Round(decoded.Height * scale));
        using var resized = scale < 1.0
            ? decoded.Resize(new SKImageInfo(width, height), new SKSamplingOptions(SKCubicResampler.Mitchell))
            : decoded.Copy();
        if (resized is null)
        {
            return null;
        }

        using var image = SKImage.FromBitmap(resized);
        using var data = kind is ArtKind.Cover or ArtKind.Hero
            ? image.Encode(SKEncodedImageFormat.Jpeg, 88)
            : image.Encode(SKEncodedImageFormat.Png, 100);
        return data?.ToArray();
    }

    private static void Write(string path, byte[] bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        File.WriteAllBytes(temp, bytes);
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>A folder name for a game: its key, made safe, with a short hash so two keys never share one.</summary>
    internal static string FolderOf(DetectedGame game)
    {
        var key = GameKey.Of(game);
        var safe = new string([.. key.Where(char.IsAsciiLetterOrDigit).Take(40)]);
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..8];
        return $"{safe}-{hash}";
    }

    private static string FileName(ArtKind kind) => kind switch
    {
        ArtKind.Cover => "cover.jpg",
        ArtKind.Hero => "hero.jpg",
        ArtKind.Logo => "logo.png",
        _ => "icon.png",
    };

    private string CachePath(string key, ArtKind kind) => Path.Combine(paths.ArtCache, key, FileName(kind));

    /// <summary>The user's choices live in the data folder: an uninstall or a cleared cache keeps them.</summary>
    private string ChosenPath(string key, ArtKind kind) => Path.Combine(paths.ArtChoices, key, FileName(kind));

    private string StatePath(string key) => Path.Combine(paths.ArtCache, key, "art.json");

    [LoggerMessage(Level = LogLevel.Debug, Message = "Art source {Source} failed for {Title}")]
    private static partial void LogSourceFailed(ILogger logger, string source, string title, Exception exception);
}

/// <summary>What was found for one kind, and when it was last looked for.</summary>
internal sealed record ArtRecord(bool Found, string? Source, DateTimeOffset Checked, bool Downloads);

/// <summary>The per-game record of where its art came from (<c>art.json</c> in the cache).</summary>
internal sealed class ArtState
{
    private readonly Dictionary<string, ArtRecord> _records;

    private ArtState(Dictionary<string, ArtRecord> records) => _records = records;

    public static ArtState Load(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                return new ArtState(JsonSerializer.Deserialize(File.ReadAllBytes(path), ArtJson.Default.DictionaryStringArtRecord)
                                    ?? []);
            }
        }
        catch (JsonException)
        {
            // A damaged record only means looking again.
        }

        return new ArtState([]);
    }

    public ArtRecord? Get(ArtKind kind) => _records.GetValueOrDefault(kind.ToString());

    public void Set(ArtKind kind, ArtRecord record) => _records[kind.ToString()] = record;

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, JsonSerializer.SerializeToUtf8Bytes(_records, ArtJson.Default.DictionaryStringArtRecord));
    }
}

[System.Text.Json.Serialization.JsonSerializable(typeof(Dictionary<string, ArtRecord>))]
internal sealed partial class ArtJson : System.Text.Json.Serialization.JsonSerializerContext;
