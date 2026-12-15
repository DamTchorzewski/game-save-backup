using System.IO.Compression;
using System.Text;

using SaveVault.Infrastructure.Saves;

namespace SaveVault.Infrastructure.Tests;

/// <summary>The guard's checks of known save formats: intact files pass, cut or damaged ones do not.</summary>
public sealed class SaveFormatTests
{
    [Theory]
    [InlineData("save.json", "{\"level\": 3, \"items\": [1, 2,],}", "json", true)]
    [InlineData("save.json", "{\"level\": 3, \"items\": [1, 2", "json", false)]
    [InlineData("save.xml", "<?xml version=\"1.0\"?><save><level>3</level></save>", "xml", true)]
    [InlineData("save.xml", "<?xml version=\"1.0\"?><save><level>3</lev", "xml", false)]
    [InlineData("save.dat", "{\"looks\": \"like json\"", null, true)]
    [InlineData("notes.txt", "plain text", null, true)]
    public void Text_formats_are_recognised_by_extension_and_checked_whole(string name, string text, string? format,
        bool intact)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(text));
        Assert.Equal((format, intact), SaveFormats.Check(name, stream));
    }

    [Fact]
    public void A_gvas_header_with_a_sane_version_is_intact()
    {
        var good = "GVAS"u8.ToArray().Concat(BitConverter.GetBytes(3)).Concat(BitConverter.GetBytes(522)).Concat(new byte[64]).ToArray();
        var bad = "GVAS"u8.ToArray().Concat(BitConverter.GetBytes(-7)).Concat(new byte[64]).ToArray();
        Assert.Equal(("gvas", true), SaveFormats.Check("slot.sav", new MemoryStream(good)));
        Assert.Equal(("gvas", false), SaveFormats.Check("slot.sav", new MemoryStream(bad)));
        Assert.Equal(("gvas", false), SaveFormats.Check("slot.sav", new MemoryStream(good[..6])));
    }

    [Fact]
    public void A_sqlite_file_cut_off_mid_page_is_broken()
    {
        var db = new byte[4096 * 3];
        "SQLite format 3\0"u8.CopyTo(db);
        db[16] = 0x10; // page size 4096, big-endian
        db[31] = 3;    // three pages
        db[27] = 1;    // change counter 1
        db[95] = 1;    // version-valid-for 1: the page count is to be trusted

        Assert.Equal(("sqlite", true), SaveFormats.Check("world.db", new MemoryStream(db)));
        Assert.Equal(("sqlite", false), SaveFormats.Check("world.db", new MemoryStream(db[..5000])));
        Assert.Equal(("sqlite", false), SaveFormats.Check("world.db", new MemoryStream(db[..8192])));
    }

    [Fact]
    public void Zip_gzip_and_png_need_their_ends()
    {
        using var zipBytes = new MemoryStream();
        using (var zip = new ZipArchive(zipBytes, ZipArchiveMode.Create, leaveOpen: true))
        {
            using var entry = zip.CreateEntry("save.bin").Open();
            entry.Write(new byte[1000]);
        }

        var zipped = zipBytes.ToArray();
        Assert.Equal(("zip", true), SaveFormats.Check("a.sav", new MemoryStream(zipped)));
        Assert.Equal(("zip", false), SaveFormats.Check("a.sav", new MemoryStream(zipped[..(zipped.Length - 30)])));

        using var gzBytes = new MemoryStream();
        using (var gz = new GZipStream(gzBytes, CompressionLevel.Fastest, leaveOpen: true))
        {
            gz.Write(Encoding.UTF8.GetBytes(new string('x', 5000) + "random tail 123456789"));
        }

        var gzipped = gzBytes.ToArray();
        Assert.Equal(("gzip", true), SaveFormats.Check("a.sav", new MemoryStream(gzipped)));
        Assert.Equal(("gzip", false), SaveFormats.Check("a.sav", new MemoryStream(gzipped[..(gzipped.Length - 6)])));

        byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, .. new byte[16], 0, 0, 0, 0, .. "IEND"u8, 0xAE, 0x42, 0x60, 0x82];
        Assert.Equal(("png", true), SaveFormats.Check("thumb.png", new MemoryStream(png)));
        Assert.Equal(("png", false), SaveFormats.Check("thumb.png", new MemoryStream(png[..^12])));
    }
}
