namespace SaveVault.Storage.Format;

/// <summary>
/// Collects compressed chunks in memory and writes them as one pack file. The pack's name is the BLAKE3 hash of its
/// bytes; it is written atomically (temporary file, flush to disk, rename).
/// </summary>
internal sealed class PackWriter : IDisposable
{
    private readonly MemoryStream _buffer = new();
    private readonly List<BlobEntry> _entries = [];

    public PackWriter() => _buffer.Write(Magic.Pack);

    public int Count => _entries.Count;

    public long Size => _buffer.Length;

    public bool IsFull => _buffer.Length >= PackFile.TargetSize;

    /// <summary>Adds a chunk, compressed when that makes it smaller.</summary>
    public void Add(ContentId id, ReadOnlySpan<byte> chunk)
    {
        var compressed = Zstd.Compress(chunk);
        if (compressed.Length < chunk.Length)
        {
            AddEncoded(id, compressed, (uint)chunk.Length, BlobEncoding.Zstd);
        }
        else
        {
            AddEncoded(id, chunk, (uint)chunk.Length, BlobEncoding.Raw);
        }
    }

    /// <summary>Adds a blob as it is stored in another pack (repacking during prune).</summary>
    public void AddEncoded(ContentId id, ReadOnlySpan<byte> blob, uint rawLength, BlobEncoding encoding)
    {
        var offset = (uint)_buffer.Length;
        _buffer.Write(blob);
        _entries.Add(new BlobEntry(id, offset, (uint)blob.Length, rawLength, encoding));
    }

    /// <summary>Writes the pack into <paramref name="layout"/> and returns its id and entries.</summary>
    public (ContentId Pack, IReadOnlyList<BlobEntry> Entries) Write(VaultLayout layout, FaultInjector faults)
    {
        _buffer.Write(PackFile.EncodeTrailer(_entries));
        var bytes = _buffer.GetBuffer().AsSpan(0, (int)_buffer.Length);
        var id = ContentId.Compute(bytes);
        AtomicFile.Write(layout.PackPath(id), bytes, faults, "pack");
        return (id, _entries.ToArray());
    }

    public void Dispose() => _buffer.Dispose();
}
