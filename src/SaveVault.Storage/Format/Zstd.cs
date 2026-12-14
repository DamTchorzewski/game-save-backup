using ZstdSharp;

namespace SaveVault.Storage.Format;

/// <summary>Zstandard helpers. One compressor per thread: they are not thread-safe and costly to create.</summary>
internal static class Zstd
{
    public const int Level = 3;

    [ThreadStatic]
    private static Compressor? t_compressor;

    [ThreadStatic]
    private static Decompressor? t_decompressor;

    public static byte[] Compress(ReadOnlySpan<byte> data)
    {
        t_compressor ??= new Compressor(Level);
        return t_compressor.Wrap(data).ToArray();
    }

    /// <summary>Decompresses one frame whose decompressed size is known.</summary>
    public static byte[] Decompress(ReadOnlySpan<byte> frame, int rawLength)
    {
        t_decompressor ??= new Decompressor();
        var output = new byte[rawLength];
        int written;
        try
        {
            written = t_decompressor.Unwrap(frame, output);
        }
        catch (ZstdException ex)
        {
            throw new CorruptDataException("A compressed block is damaged.", ex);
        }

        if (written != rawLength)
        {
            throw new CorruptDataException($"A compressed block has {written} bytes, expected {rawLength}.");
        }

        return output;
    }

    /// <summary>Decompresses one frame of unknown size (index files and snapshots).</summary>
    public static byte[] Decompress(ReadOnlySpan<byte> frame)
    {
        t_decompressor ??= new Decompressor();
        try
        {
            return t_decompressor.Unwrap(frame).ToArray();
        }
        catch (ZstdException ex)
        {
            throw new CorruptDataException("A compressed block is damaged.", ex);
        }
    }
}
