using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Xml;

namespace SaveVault.Infrastructure.Saves;

/// <summary>
/// Save formats the Corruption Guard knows well enough to check whole (ADR 0007, docs/storage-format.md): it recognises a file
/// by its first bytes or its extension and says whether the file is complete. A file whose format was intact in the
/// last good snapshot and is broken now is flagged.
/// </summary>
internal static class SaveFormats
{
    /// <summary>Files larger than this are recognised but not checked whole.</summary>
    public const long MaxChecked = 32L * 1024 * 1024;

    public const string Gvas = "gvas";
    public const string Sqlite = "sqlite";
    public const string Json = "json";
    public const string Xml = "xml";
    public const string Zip = "zip";
    public const string Gzip = "gzip";
    public const string Png = "png";

    /// <summary>The format of a file and whether it is intact; (null, true) for a format this does not know.</summary>
    public static (string? Format, bool Valid) Check(string path, Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var size = stream.Length;
        Span<byte> head = stackalloc byte[16];
        stream.Position = 0;
        var read = stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
        head = head[..read];
        var format = Recognise(path, head);
        if (format is null || size > MaxChecked)
        {
            return (format, true);
        }

        stream.Position = 0;
        try
        {
            return (format, format switch
            {
                Gvas => CheckGvas(stream),
                Sqlite => CheckSqlite(stream, size),
                Json => CheckJson(stream),
                Xml => CheckXml(stream),
                Zip => CheckZip(stream, size),
                Gzip => CheckGzip(stream, size),
                Png => CheckPng(stream, size),
                _ => true,
            });
        }
        catch (Exception ex) when (ex is JsonException or XmlException or InvalidDataException or EndOfStreamException
                                       or DecoderFallbackException)
        {
            return (format, false);
        }
    }

    internal static string? Recognise(string path, ReadOnlySpan<byte> head)
    {
        if (head.StartsWith("GVAS"u8))
        {
            return Gvas;
        }

        if (head.StartsWith("SQLite format 3\0"u8))
        {
            return Sqlite;
        }

        if (head.StartsWith("PK\x03\x04"u8))
        {
            return Zip;
        }

        if (head.StartsWith((ReadOnlySpan<byte>)[0x1F, 0x8B]))
        {
            return Gzip;
        }

        if (head.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]))
        {
            return Png;
        }

        // Text formats only by extension too: plenty of binary saves begin with '{' or '<' by chance.
        var extension = Path.GetExtension(path).ToLowerInvariant();
        var first = FirstNonSpace(head);
        return extension switch
        {
            ".json" when first is (byte)'{' or (byte)'[' => Json,
            ".xml" or ".config" when first is (byte)'<' => Xml,
            _ => null,
        };
    }

    private static byte? FirstNonSpace(ReadOnlySpan<byte> head)
    {
        // A UTF-8 byte order mark is skipped.
        if (head.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]))
        {
            head = head[3..];
        }

        foreach (var b in head)
        {
            if (b is not ((byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n'))
            {
                return b;
            }
        }

        return null;
    }

    /// <summary>Unreal Engine: "GVAS", then the save game version (1 to 16) and the package version.</summary>
    private static bool CheckGvas(Stream stream)
    {
        Span<byte> header = stackalloc byte[12];
        stream.ReadExactly(header);
        var saveGameVersion = BinaryPrimitives.ReadInt32LittleEndian(header[4..]);
        var packageVersion = BinaryPrimitives.ReadInt32LittleEndian(header[8..]);
        return saveGameVersion is >= 1 and <= 16 && packageVersion is > 0 and < 100_000;
    }

    /// <summary>SQLite: a page size that is a power of two, a whole number of pages, at least as many as the header says.</summary>
    private static bool CheckSqlite(Stream stream, long size)
    {
        Span<byte> header = stackalloc byte[100];
        stream.ReadExactly(header);
        var raw = BinaryPrimitives.ReadUInt16BigEndian(header[16..]);
        long pageSize = raw == 1 ? 65536 : raw;
        if (pageSize < 512 || (pageSize & (pageSize - 1)) != 0 || size % pageSize != 0)
        {
            return false;
        }

        var pages = BinaryPrimitives.ReadUInt32BigEndian(header[28..]);
        var changeCounter = BinaryPrimitives.ReadUInt32BigEndian(header[24..]);
        var validFor = BinaryPrimitives.ReadUInt32BigEndian(header[92..]);
        return pages == 0 || changeCounter != validFor || pages * pageSize <= size;
    }

    private static bool CheckJson(Stream stream)
    {
        using var document = JsonDocument.Parse(stream, new JsonDocumentOptions
        {
            AllowTrailingCommas = true,
            CommentHandling = JsonCommentHandling.Skip,
            MaxDepth = 256,
        });
        return true;
    }

    private static bool CheckXml(Stream stream)
    {
        using var reader = XmlReader.Create(stream, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Ignore,
            XmlResolver = null,
            CloseInput = false,
        });
        while (reader.Read())
        {
        }

        return true;
    }

    /// <summary>A zip is complete when its end-of-central-directory record is in the last 64 KiB.</summary>
    private static bool CheckZip(Stream stream, long size)
    {
        var tail = (int)Math.Min(size, 65_557);
        var buffer = new byte[tail];
        stream.Position = size - tail;
        stream.ReadExactly(buffer);
        return buffer.AsSpan().LastIndexOf("PK\x05\x06"u8) >= 0;
    }

    /// <summary>A gzip file inflates without error to the length its trailer gives (modulo 2^32).</summary>
    private static bool CheckGzip(Stream stream, long size)
    {
        if (size < 18)
        {
            return false;
        }

        Span<byte> trailer = stackalloc byte[4];
        stream.Position = size - 4;
        stream.ReadExactly(trailer);
        var expected = BinaryPrimitives.ReadUInt32LittleEndian(trailer);
        stream.Position = 0;
        using var gzip = new GZipStream(stream, CompressionMode.Decompress, leaveOpen: true);
        var buffer = new byte[81920];
        long total = 0;
        int read;
        while ((read = gzip.Read(buffer)) > 0)
        {
            total += read;
            if (total > 16 * MaxChecked)
            {
                return true;
            }
        }

        return (uint)total == expected;
    }

    /// <summary>A PNG ends with its IEND chunk.</summary>
    private static bool CheckPng(Stream stream, long size)
    {
        if (size < 20)
        {
            return false;
        }

        Span<byte> tail = stackalloc byte[12];
        stream.Position = size - 12;
        stream.ReadExactly(tail);
        return tail[4..8].SequenceEqual("IEND"u8);
    }
}
