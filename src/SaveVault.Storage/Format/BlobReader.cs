namespace SaveVault.Storage.Format;

/// <summary>Reads chunks from packs, keeping a few packs open, and verifies each chunk against its id.</summary>
internal sealed class BlobReader(VaultLayout layout) : IDisposable
{
    private const int MaxOpenPacks = 8;

    private readonly Dictionary<ContentId, FileStream> _open = [];
    private readonly Queue<ContentId> _order = new();

    /// <summary>The blob as it is stored (compressed or raw), without decoding.</summary>
    public byte[] ReadEncoded(BlobLocation location)
    {
        var stream = Get(location.Pack);
        if (location.Offset + (long)location.Length > stream.Length)
        {
            throw new CorruptDataException($"Pack {location.Pack.ToShortString()} is shorter than its index says.");
        }

        var bytes = new byte[location.Length];
        stream.Position = location.Offset;
        stream.ReadExactly(bytes);
        return bytes;
    }

    /// <summary>The chunk, decompressed and checked: its BLAKE3 hash must be <paramref name="id"/>.</summary>
    public byte[] Read(ContentId id, BlobLocation location)
    {
        var data = Decode(ReadEncoded(location), location.RawLength, location.Encoding);
        if (ContentId.Compute(data) != id)
        {
            throw new CorruptDataException(
                $"Chunk {id.ToShortString()} in pack {location.Pack.ToShortString()} does not match its hash.");
        }

        return data;
    }

    public static byte[] Decode(byte[] blob, uint rawLength, BlobEncoding encoding) => encoding switch
    {
        BlobEncoding.Raw when blob.Length == rawLength => blob,
        BlobEncoding.Raw => throw new CorruptDataException("A stored chunk has the wrong length."),
        BlobEncoding.Zstd => Zstd.Decompress(blob, checked((int)rawLength)),
        _ => throw new CorruptDataException($"Unknown blob encoding {encoding}."),
    };

    private FileStream Get(ContentId pack)
    {
        if (_open.TryGetValue(pack, out var stream))
        {
            return stream;
        }

        if (_open.Count >= MaxOpenPacks)
        {
            var oldest = _order.Dequeue();
            _open.Remove(oldest, out var closing);
            closing?.Dispose();
        }

        var path = layout.PackPath(pack);
        try
        {
            stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.RandomAccess);
        }
        catch (FileNotFoundException ex)
        {
            throw new CorruptDataException($"Pack {pack.ToShortString()} is missing.", ex);
        }
        catch (DirectoryNotFoundException ex)
        {
            throw new CorruptDataException($"Pack {pack.ToShortString()} is missing.", ex);
        }

        _open[pack] = stream;
        _order.Enqueue(pack);
        return stream;
    }

    public void Dispose()
    {
        foreach (var stream in _open.Values)
        {
            stream.Dispose();
        }

        _open.Clear();
    }
}
