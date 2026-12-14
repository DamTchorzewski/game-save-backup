using System.Buffers.Binary;

namespace SaveVault.Storage.Format;

/// <summary>
/// A pack: the magic, the blobs one after another, then a trailer listing them, its length and an end magic.
/// The trailer makes every pack self-describing, so a lost index can be rebuilt (docs/storage-format.md).
/// </summary>
internal static class PackFile
{
    /// <summary>A pack is closed once its blobs reach this size.</summary>
    public const int TargetSize = 8 * 1024 * 1024;

    public static byte[] EncodeTrailer(IReadOnlyList<BlobEntry> entries)
    {
        var body = new byte[4 + (entries.Count * BlobEntry.EncodedSize)];
        BinaryPrimitives.WriteUInt32LittleEndian(body, (uint)entries.Count);
        var offset = 4;
        foreach (var entry in entries)
        {
            WriteEntry(body.AsSpan(offset), entry);
            offset += BlobEntry.EncodedSize;
        }

        var trailer = new byte[body.Length + 4 + Magic.Length];
        body.CopyTo(trailer, 0);
        BinaryPrimitives.WriteUInt32LittleEndian(trailer.AsSpan(body.Length), (uint)body.Length);
        Magic.PackEnd.CopyTo(trailer.AsSpan(body.Length + 4));
        return trailer;
    }

    /// <summary>Reads the trailer of a pack; validates the magic numbers and that every blob lies inside the pack.</summary>
    public static IReadOnlyList<BlobEntry> ReadTrailer(Stream pack, string name)
    {
        var length = pack.Length;
        if (length < Magic.Length + 4 + 4 + Magic.Length)
        {
            throw new CorruptDataException($"Pack {name} is too short.");
        }

        Span<byte> head = stackalloc byte[Magic.Length];
        pack.Position = 0;
        pack.ReadExactly(head);
        Magic.Expect(head, Magic.Pack, $"Pack {name}");

        Span<byte> tail = stackalloc byte[4 + Magic.Length];
        pack.Position = length - tail.Length;
        pack.ReadExactly(tail);
        Magic.Expect(tail[4..], Magic.PackEnd, $"Pack {name} (end)");
        var bodyLength = BinaryPrimitives.ReadUInt32LittleEndian(tail);
        if (bodyLength < 4 || bodyLength > length - Magic.Length - tail.Length)
        {
            throw new CorruptDataException($"Pack {name} has a damaged trailer.");
        }

        var body = new byte[bodyLength];
        var blobsEnd = length - tail.Length - bodyLength;
        pack.Position = blobsEnd;
        pack.ReadExactly(body);
        var count = BinaryPrimitives.ReadUInt32LittleEndian(body);
        if ((ulong)count * BlobEntry.EncodedSize != bodyLength - 4)
        {
            throw new CorruptDataException($"Pack {name} has a damaged trailer.");
        }

        var entries = new BlobEntry[count];
        for (var i = 0; i < count; i++)
        {
            var entry = ReadEntry(body.AsSpan(4 + (i * BlobEntry.EncodedSize)));
            if (entry.Offset < Magic.Length || entry.Offset + (ulong)entry.Length > (ulong)blobsEnd)
            {
                throw new CorruptDataException($"Pack {name} lists a blob outside the pack.");
            }

            entries[i] = entry;
        }

        return entries;
    }

    public static void WriteEntry(Span<byte> destination, BlobEntry entry)
    {
        entry.Id.WriteTo(destination);
        BinaryPrimitives.WriteUInt32LittleEndian(destination[32..], entry.Offset);
        BinaryPrimitives.WriteUInt32LittleEndian(destination[36..], entry.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(destination[40..], entry.RawLength);
        destination[44] = (byte)entry.Encoding;
    }

    public static BlobEntry ReadEntry(ReadOnlySpan<byte> source)
    {
        var encoding = (BlobEncoding)source[44];
        if (encoding is not (BlobEncoding.Raw or BlobEncoding.Zstd))
        {
            throw new CorruptDataException($"Unknown blob encoding {source[44]}.");
        }

        return new BlobEntry(
            ContentId.FromBytes(source[..32]),
            BinaryPrimitives.ReadUInt32LittleEndian(source[32..]),
            BinaryPrimitives.ReadUInt32LittleEndian(source[36..]),
            BinaryPrimitives.ReadUInt32LittleEndian(source[40..]),
            encoding);
    }
}
