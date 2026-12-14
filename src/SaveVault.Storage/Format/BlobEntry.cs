namespace SaveVault.Storage.Format;

/// <summary>Where a chunk lives: its pack, its byte range in the pack, its size before compression.</summary>
public readonly record struct BlobLocation(ContentId Pack, uint Offset, uint Length, uint RawLength, BlobEncoding Encoding);

/// <summary>A chunk id with its place in a pack, as written in a pack trailer and an index file.</summary>
public readonly record struct BlobEntry(ContentId Id, uint Offset, uint Length, uint RawLength, BlobEncoding Encoding)
{
    /// <summary>Bytes of one entry in a pack trailer or an index file.</summary>
    public const int EncodedSize = ContentId.Size + 4 + 4 + 4 + 1;
}

public enum BlobEncoding : byte
{
    /// <summary>The chunk as it is (compression did not make it smaller).</summary>
    Raw = 0,

    /// <summary>One Zstandard frame.</summary>
    Zstd = 1,
}
