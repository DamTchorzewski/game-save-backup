using System.Buffers.Binary;
using System.Net;
using System.Text;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

using SaveVault.Application.Games;
using SaveVault.Domain.Games;
using SaveVault.Infrastructure.Art;
using SaveVault.Infrastructure.Games.Launchers;
using SaveVault.Infrastructure.Platform;

using SkiaSharp;

namespace SaveVault.Infrastructure.Tests;

/// <summary>Game art from every source, with generated images and a fake network.</summary>
public sealed class GameArtTests : IDisposable
{
    private readonly string _root =
        PathText.Normalize(Path.Combine(Path.GetTempPath(), "savevault-tests", Guid.NewGuid().ToString("N")));

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 16, 12, 0, 0, TimeSpan.Zero));
    private readonly FakeCdn _cdn = new();
    private ArtSettings _settings = new(Download: false, SteamGridDbKey: null);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string Steam => Path.Combine(_root, "steam");

    private string LutrisData => Path.Combine(_root, "lutris");

    private string Heroic => Path.Combine(_root, "heroic");

    private string Galaxy => Path.Combine(_root, "galaxy");

    private GameArtService Service() => new(
        new AppPaths(Path.Combine(_root, "data"), Path.Combine(_root, "cache")),
        new LauncherLocations([Steam], [], [Heroic], [], [LutrisData], [], GalaxyFolders: [Galaxy]),
        new HttpClient(_cdn),
        () => _settings,
        _time,
        NullLogger<GameArtService>.Instance);

    private static DetectedGame Game(string title, InstalledGame? install = null, long? steamId = null) =>
        new(title, install, [], steamId);

    [Fact]
    public async Task Steam_library_cache_gives_every_kind_without_the_network()
    {
        Write(Path.Combine(Steam, "appcache", "librarycache", "4242", "library_600x900.jpg"), Image(600, 900));
        Write(Path.Combine(Steam, "appcache", "librarycache", "4242", "a1b2", "library_hero.jpg"), Image(1920, 620));
        Write(Path.Combine(Steam, "appcache", "librarycache", "4242_logo.png"), Image(640, 360, png: true));
        using var service = Service();

        var art = await service.GetAsync(Game("Hollow Depths", steamId: 4242), Ct);

        Assert.Equal((400, 600), Size(art.Cover));
        Assert.Equal((1600, 517), Size(art.Hero));
        Assert.Equal((569, 320), Size(art.Logo));
        Assert.Null(art.Icon);
        Assert.Empty(_cdn.Requests);
    }

    [Fact]
    public async Task Lutris_and_gog_galaxy_art_is_read_from_their_folders()
    {
        Write(Path.Combine(LutrisData, "coverart", "tidebreaker.jpg"), Image(264, 352));
        Write(Path.Combine(LutrisData, "banners", "tidebreaker.jpg"), Image(184, 69));
        GalaxyDatabase(("gog_1207", "verticalCover", "a7c9.webp"), ("gog_1207", "logo", "logo-1207.png"));
        Write(Path.Combine(Galaxy, "webcache", "51234", "gog", "1207", "a7c9.webp"), Image(342, 482, webp: true));
        Write(Path.Combine(Galaxy, "webcache", "51234", "gog", "1207", "logo-1207.png"), Image(400, 160, png: true));
        using var service = Service();

        var lutris = await service.GetAsync(Game("Tidebreaker",
            new InstalledGame("Tidebreaker", Store.Other, "Lutris", "tidebreaker", _root)), Ct);
        var gog = await service.GetAsync(Game("Starfall Tactics",
            new InstalledGame("Starfall Tactics", Store.Gog, "GOG", "1207", _root)), Ct);

        Assert.Equal((264, 352), Size(lutris.Cover));
        Assert.Equal((184, 69), Size(lutris.Hero));
        Assert.Equal((342, 482), Size(gog.Cover));
        Assert.Equal((400, 160), Size(gog.Logo));
    }

    [Fact]
    public async Task Nothing_is_downloaded_until_downloads_are_turned_on_then_the_steam_cdn_serves_any_store()
    {
        _cdn.Serve($"{GameArtService.SteamCdn}4243/library_600x900_2x.jpg", Image(600, 900));
        _cdn.Serve($"{GameArtService.SteamCdn}4243/library_hero.jpg", Image(1920, 620));
        var epicCopy = Game("Lantern Keep", new InstalledGame("Lantern Keep", Store.Epic, "Epic Games", "Owl", _root), 4243);
        using var service = Service();

        var offline = await service.GetAsync(epicCopy, Ct);
        _settings = _settings with { Download = true };
        var online = await service.GetAsync(epicCopy, Ct);

        Assert.Null(offline.Cover);
        Assert.NotNull(online.Cover);
        Assert.NotNull(online.Hero);
        Assert.All(_cdn.Requests, r => Assert.StartsWith(GameArtService.SteamCdn, r, StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_miss_is_not_asked_again_for_a_week()
    {
        _settings = new ArtSettings(Download: true, null);
        using var service = Service();
        var game = Game("Unknown Game", steamId: 99);

        await service.GetAsync(game, Ct);
        var first = _cdn.Requests.Count;
        await service.GetAsync(game, Ct);
        _time.Advance(TimeSpan.FromDays(8));
        await service.GetAsync(game, Ct);

        Assert.True(first > 0);
        Assert.Equal(first * 2, _cdn.Requests.Count);
    }

    [Fact]
    public async Task Heroic_urls_and_steamgriddb_fill_in_for_games_steam_does_not_know()
    {
        Directory.CreateDirectory(Path.Combine(Heroic, "store_cache"));
        File.WriteAllText(Path.Combine(Heroic, "store_cache", "legendary_library.json"), """
            {"library":[{"app_name":"Falcon","title":"Skyward Run","art_square":"https://cdn.example/sq.jpg",
              "art_cover":"https://cdn.example/wide.jpg"}]}
            """);
        _cdn.Serve("https://cdn.example/sq.jpg", Image(1200, 1600));
        _cdn.Serve("https://cdn.example/wide.jpg", Image(2560, 1440));
        _cdn.Serve($"{GameArtService.SteamGridDb}search/autocomplete/Skyward%20Run", Json("""{"data":[{"id":77}]}"""));
        _cdn.Serve($"{GameArtService.SteamGridDb}logos/game/77",
            Json("""{"data":[{"url":"https://cdn.example/logo.png","thumb":"https://cdn.example/logo-t.png"}]}"""));
        _cdn.Serve("https://cdn.example/logo.png", Image(800, 300, png: true));
        _settings = new ArtSettings(Download: true, SteamGridDbKey: "user-key");
        using var service = Service();

        var art = await service.GetAsync(Game("Skyward Run",
            new InstalledGame("Skyward Run", Store.Epic, "Heroic", "Falcon", _root)), Ct);

        Assert.Equal((400, 533), Size(art.Cover));
        Assert.Equal((1244, 700), Size(art.Hero));
        Assert.Equal((640, 240), Size(art.Logo));
        Assert.Contains(_cdn.Authorizations, a => a == "Bearer user-key");
        Assert.DoesNotContain(_cdn.Authorizations.Where((_, i) => !_cdn.Requests[i].StartsWith(GameArtService.SteamGridDb,
            StringComparison.Ordinal)), a => a is not null);
    }

    [Fact]
    public async Task The_icon_comes_from_the_game_executable()
    {
        var install = Path.Combine(_root, "games", "Neon Drift 2088");
        Write(Path.Combine(install, "NeonDrift.exe"), PeWithIcon(Image(64, 64, png: true)));
        Write(Path.Combine(install, "unins000.exe"), new byte[4096]);
        using var service = Service();

        var art = await service.GetAsync(Game("Neon Drift 2088",
            new InstalledGame("Neon Drift 2088", Store.Epic, "Epic Games", "Neon", PathText.Normalize(install))), Ct);

        Assert.Equal((64, 64), Size(art.Icon));
    }

    [Fact]
    public void Exe_icons_come_out_of_classic_bitmap_icons_too()
    {
        var bmp = new byte[40 + (16 * 16 * 4) + (16 * 4)];
        BinaryPrimitives.WriteInt32LittleEndian(bmp, 40);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(4), 16);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(8), 32);
        BinaryPrimitives.WriteInt16LittleEndian(bmp.AsSpan(12), 1);
        BinaryPrimitives.WriteInt16LittleEndian(bmp.AsSpan(14), 32);
        bmp.AsSpan(40, 16 * 16 * 4).Fill(0xC0);

        var ico = ExeIcon.Extract(PeWithIcon(bmp, width: 16, bits: 32));

        Assert.NotNull(ico);
        using var decoded = SKBitmap.Decode(ico);
        Assert.Equal(16, decoded.Width);
        Assert.Null(ExeIcon.Extract("not a pe file"u8));
    }

    [Fact]
    public async Task The_users_choice_wins_and_survives_a_cleared_cache_until_reset()
    {
        Write(Path.Combine(Steam, "appcache", "librarycache", "4242", "library_600x900.jpg"), Image(600, 900));
        var mine = Path.Combine(_root, "my-cover.png");
        Write(mine, Image(300, 450, png: true));
        var game = Game("Hollow Depths", steamId: 4242);
        using var service = Service();

        await service.GetAsync(game, Ct);
        await service.SetAsync(game, ArtKind.Cover, mine, Ct);
        Directory.Delete(Path.Combine(_root, "cache"), recursive: true);
        var chosen = await service.GetAsync(game, Ct);
        Assert.Equal((300, 450), Size(chosen.Cover));
        Assert.StartsWith(Path.Combine(_root, "data"), chosen.Cover, StringComparison.Ordinal);

        await service.ResetAsync(game, ArtKind.Cover, Ct);
        var automatic = await service.GetAsync(game, Ct);
        Assert.Equal((400, 600), Size(automatic.Cover));
        await Assert.ThrowsAsync<InvalidDataException>(() =>
        {
            File.WriteAllText(mine, "not an image");
            return service.SetAsync(game, ArtKind.Cover, mine, Ct);
        });
    }

    [Fact]
    public async Task Choices_come_from_steamgriddb_only_with_a_key_and_downloads_on()
    {
        _cdn.Serve($"{GameArtService.SteamGridDb}games/steam/4242", Json("""{"data":{"id":5}}"""));
        _cdn.Serve($"{GameArtService.SteamGridDb}grids/game/5?dimensions=600x900",
            Json("""{"data":[{"url":"https://cdn.example/a.png","thumb":"https://cdn.example/a-t.png"},{"url":"https://cdn.example/b.png"}]}"""));
        using var service = Service();
        var game = Game("Hollow Depths", steamId: 4242);

        var none = await service.ChoicesAsync(game, ArtKind.Cover, Ct);
        _settings = new ArtSettings(true, "k");
        var choices = await service.ChoicesAsync(game, ArtKind.Cover, Ct);

        Assert.Empty(none);
        Assert.Equal(["https://cdn.example/a-t.png", "https://cdn.example/b.png"], choices.Select(c => c.Thumbnail));
    }

    // ---- helpers --------------------------------------------------------------------------------------------------

    private static byte[] Image(int width, int height, bool png = false, bool webp = false)
    {
        using var bitmap = new SKBitmap(width, height);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(new SKColor(0x30, 0x60, 0x90));
        }

        using var image = SKImage.FromBitmap(bitmap);
        var format = png ? SKEncodedImageFormat.Png : webp ? SKEncodedImageFormat.Webp : SKEncodedImageFormat.Jpeg;
        using var data = image.Encode(format, 90);
        return data.ToArray();
    }

    private static byte[] Json(string text) => Encoding.UTF8.GetBytes(text);

    private static (int, int) Size(string? path)
    {
        Assert.NotNull(path);
        using var bitmap = SKBitmap.Decode(path);
        return (bitmap.Width, bitmap.Height);
    }

    private static void Write(string path, byte[] bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
    }

    private void GalaxyDatabase(params (string ReleaseKey, string Type, string File)[] rows)
    {
        Directory.CreateDirectory(Path.Combine(Galaxy, "storage"));
        using var connection = new SqliteConnection(
            $"Data Source={Path.Combine(Galaxy, "storage", "galaxy-2.0.db")};Pooling=false");
        connection.Open();
        using var create = connection.CreateCommand();
        create.CommandText = """
            CREATE TABLE WebCache (id INTEGER PRIMARY KEY, releaseKey TEXT, userId INTEGER);
            CREATE TABLE WebCacheResourceTypes (id INTEGER PRIMARY KEY, type TEXT);
            CREATE TABLE WebCacheResources (webCacheId INTEGER, webCacheResourceTypeId INTEGER, filename TEXT);
            INSERT INTO WebCacheResourceTypes VALUES (1, 'verticalCover'), (2, 'background'), (3, 'logo'), (4, 'squareIcon');
            """;
        create.ExecuteNonQuery();
        var id = 0;
        foreach (var (releaseKey, type, file) in rows)
        {
            id++;
            using var insert = connection.CreateCommand();
            insert.CommandText = """
                INSERT INTO WebCache VALUES ($id, $key, 51234);
                INSERT INTO WebCacheResources
                SELECT $id, t.id, $file FROM WebCacheResourceTypes t WHERE t.type = $type;
                """;
            insert.Parameters.AddWithValue("$id", id);
            insert.Parameters.AddWithValue("$key", releaseKey);
            insert.Parameters.AddWithValue("$file", file);
            insert.Parameters.AddWithValue("$type", type);
            insert.ExecuteNonQuery();
        }
    }

    /// <summary>
    /// A minimal PE32 file: headers, one section holding a resource tree with one RT_GROUP_ICON and one RT_ICON.
    /// </summary>
    internal static byte[] PeWithIcon(byte[] icon, int width = 64, int bits = 32)
    {
        const int Header = 0x80;
        const int Optional = Header + 24;
        const int OptionalSize = 224;
        const int SectionTable = Optional + OptionalSize;
        const int Raw = 0x200;
        const uint Rva = 0x1000;

        // Resource section layout: root dir, type dirs, name dirs, language dirs, data entries, group data, icon data.
        var section = new List<byte>();
        void U16(int v) => section.AddRange(BitConverter.GetBytes((ushort)v));
        void U32(uint v) => section.AddRange(BitConverter.GetBytes(v));
        void Directory(params (uint Id, uint Target)[] entries)
        {
            U32(0);
            U32(0);
            U16(0);
            U16(0);
            U16(0);
            U16(entries.Length);
            foreach (var (id, target) in entries)
            {
                U32(id);
                U32(target);
            }
        }

        const uint Dir = 0x80000000;
        Directory((3, Dir | 0x30), (14, Dir | 0x48));             // 0x00: root, 16 + 2*8 = 32 bytes
        section.AddRange(new byte[0x30 - section.Count]);
        Directory((1, Dir | 0x60));                                // 0x30: RT_ICON → id 1
        Directory((1, Dir | 0x78));                                // 0x48: RT_GROUP_ICON → id 1
        Directory((0x409, 0x90));                                  // 0x60: icon language → data entry
        Directory((0x409, 0xA0));                                  // 0x78: group language → data entry
        var groupData = 0xB0;
        var iconData = groupData + 6 + 14;
        U32(Rva + (uint)iconData);                                 // 0x90: icon data entry
        U32((uint)icon.Length);
        U32(0);
        U32(0);
        U32(Rva + (uint)groupData);                                // 0xA0: group data entry
        U32(20);
        U32(0);
        U32(0);
        U16(0);                                                    // 0xB0: GRPICONDIR
        U16(1);
        U16(1);
        section.Add((byte)(width >= 256 ? 0 : width));
        section.Add((byte)(width >= 256 ? 0 : width));
        section.Add(0);
        section.Add(0);
        U16(1);
        U16(bits);
        U32((uint)icon.Length);
        U16(1);
        section.AddRange(icon);

        var file = new byte[Raw + section.Count];
        file[0] = (byte)'M';
        file[1] = (byte)'Z';
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(0x3C), Header);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(Header), 0x00004550);
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(Header + 6), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(Header + 20), OptionalSize);
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(Optional), 0x10B);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(Optional + 96 + 16), Rva);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(Optional + 96 + 20), (uint)section.Count);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(SectionTable + 8), (uint)section.Count);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(SectionTable + 12), Rva);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(SectionTable + 16), (uint)section.Count);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(SectionTable + 20), Raw);
        section.ToArray().CopyTo(file, Raw);
        return file;
    }

    public void Dispose()
    {
        try
        {
            System.IO.Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private sealed class FakeCdn : HttpMessageHandler
    {
        private readonly Dictionary<string, byte[]> _files = new(StringComparer.Ordinal);

        public List<string> Requests { get; } = [];

        public List<string?> Authorizations { get; } = [];

        public void Serve(string url, byte[] body) => _files[url] = body;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var url = request.RequestUri!.OriginalString;
            Requests.Add(url);
            Authorizations.Add(request.Headers.Authorization?.ToString());
            return Task.FromResult(_files.TryGetValue(url, out var body)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }
}
