using System.Buffers.Binary;

namespace SaveVault.Storage.Format;

/// <summary>An index file: for a set of packs, the blobs each one holds. Magic, then one Zstandard frame.</summary>
internal static class IndexFile
{
    public static byte[] Encode(IReadOnlyDictionary<ContentId, IReadOnlyList<BlobEntry>> packs)
    {
        using var body = new MemoryStream();
        Span<byte> number = stackalloc byte[4];
        Span<byte> entry = stackalloc byte[BlobEntry.EncodedSize];
        Span<byte> id = stackalloc byte[ContentId.Size];
        BinaryPrimitives.WriteUInt32LittleEndian(number, (uint)packs.Count);
        body.Write(number);
        foreach (var (pack, entries) in packs.OrderBy(p => p.Key))
        {
            pack.WriteTo(id);
            body.Write(id);
            BinaryPrimitives.WriteUInt32LittleEndian(number, (uint)entries.Count);
            body.Write(number);
            foreach (var blob in entries)
            {
                PackFile.WriteEntry(entry, blob);
                body.Write(entry);
            }
        }

        var compressed = Zstd.Compress(body.GetBuffer().AsSpan(0, (int)body.Length));
        var file = new byte[Magic.Length + compressed.Length];
        Magic.Index.CopyTo(file);
        compressed.CopyTo(file, Magic.Length);
        return file;
    }

    public static Dictionary<ContentId, IReadOnlyList<BlobEntry>> Decode(ReadOnlySpan<byte> file, string name)
    {
        Magic.Expect(file, Magic.Index, $"Index {name}");
        var body = Zstd.Decompress(file[Magic.Length..]);
        var result = new Dictionary<ContentId, IReadOnlyList<BlobEntry>>();
        var span = body.AsSpan();
        try
        {
            var packCount = BinaryPrimitives.ReadUInt32LittleEndian(span);
            var offset = 4;
            for (var p = 0; p < packCount; p++)
            {
                var pack = ContentId.FromBytes(span.Slice(offset, ContentId.Size));
                offset += ContentId.Size;
                var count = BinaryPrimitives.ReadUInt32LittleEndian(span[offset..]);
                offset += 4;
                var entries = new BlobEntry[count];
                for (var i = 0; i < count; i++)
                {
                    entries[i] = PackFile.ReadEntry(span.Slice(offset, BlobEntry.EncodedSize));
                    offset += BlobEntry.EncodedSize;
                }

                result[pack] = entries;
            }

            if (offset != span.Length)
            {
                throw new CorruptDataException($"Index {name} has trailing bytes.");
            }
        }
        catch (ArgumentOutOfRangeException ex)
        {
            throw new CorruptDataException($"Index {name} is truncated.", ex);
        }

        return result;
    }
}
