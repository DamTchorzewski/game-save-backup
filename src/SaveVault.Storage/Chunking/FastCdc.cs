using System.Buffers.Binary;
using System.Numerics;

namespace SaveVault.Storage.Chunking;

/// <summary>
/// FastCDC content-defined chunking (Xia et al., 2016/2020) with normalized chunking: a gear rolling hash over the
/// data, a harder mask before the average size and an easier one after it, so chunk sizes cluster around the average.
/// The gear table is derived from BLAKE3 (docs/storage-format.md), so it is reproducible from the documentation.
/// </summary>
public sealed class FastCdc
{
    private const string GearSeed = "SaveVault FastCDC gear table v1";

    private static readonly ulong[] Gear = BuildGear();

    private readonly ulong _maskHard;
    private readonly ulong _maskEasy;

    public FastCdc(ChunkerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();
        Options = options;
        var bits = BitOperations.Log2((uint)options.AverageSize);
        _maskHard = TopBits(bits + 2);
        _maskEasy = TopBits(bits - 2);
    }

    public ChunkerOptions Options { get; }

    /// <summary>
    /// The length of the first chunk of <paramref name="data"/>. <paramref name="data"/> holds the rest of the input
    /// (or at least <see cref="ChunkerOptions.MaxSize"/> bytes of it); the result is never more than either.
    /// </summary>
    public int Cut(ReadOnlySpan<byte> data)
    {
        var n = data.Length;
        if (n <= Options.MinSize)
        {
            return n;
        }

        if (n > Options.MaxSize)
        {
            n = Options.MaxSize;
        }

        var normal = Math.Min(Options.AverageSize, n);
        ulong hash = 0;
        var i = Options.MinSize;
        for (; i < normal; i++)
        {
            hash = (hash << 1) + Gear[data[i]];
            if ((hash & _maskHard) == 0)
            {
                return i + 1;
            }
        }

        for (; i < n; i++)
        {
            hash = (hash << 1) + Gear[data[i]];
            if ((hash & _maskEasy) == 0)
            {
                return i + 1;
            }
        }

        return n;
    }

    /// <summary>Splits a buffer held in memory; used by tests and small inputs.</summary>
    public IEnumerable<ReadOnlyMemory<byte>> Split(ReadOnlyMemory<byte> data)
    {
        var offset = 0;
        while (offset < data.Length)
        {
            var length = Cut(data.Span[offset..]);
            yield return data.Slice(offset, length);
            offset += length;
        }
    }

    // The top `count` bits of a 64-bit word: in a gear hash shifted left, those bits depend on the most bytes.
    private static ulong TopBits(int count) => count >= 64 ? ulong.MaxValue : ((1UL << count) - 1) << (64 - count);

    private static ulong[] BuildGear()
    {
        var bytes = new byte[256 * sizeof(ulong)];
        using var hasher = Blake3.Hasher.New();
        hasher.Update(System.Text.Encoding.ASCII.GetBytes(GearSeed));
        hasher.Finalize(bytes);
        var gear = new ulong[256];
        for (var i = 0; i < gear.Length; i++)
        {
            gear[i] = BinaryPrimitives.ReadUInt64LittleEndian(bytes.AsSpan(i * sizeof(ulong)));
        }

        return gear;
    }
}
