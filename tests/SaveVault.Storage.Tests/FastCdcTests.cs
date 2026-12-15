using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;

using SaveVault.Storage.Chunking;

namespace SaveVault.Storage.Tests;

public sealed class FastCdcTests
{
    private static readonly FastCdc Small = new(new ChunkerOptions(256, 1024, 8192));

    [Property(MaxTest = 200)]
    public bool Chunks_concatenate_to_the_input(byte[] input, PositiveInt seed)
    {
        // FsCheck's byte arrays are short; append a deterministic tail so most inputs span several chunks.
        var data = input.Concat(Data.SaveLike(seed.Get % 40_000, seed.Get)).ToArray();
        var joined = Small.Split(data).SelectMany(c => c.ToArray()).ToArray();
        return joined.AsSpan().SequenceEqual(data);
    }

    [Property(MaxTest = 200)]
    public bool Chunks_stay_within_the_size_limits(PositiveInt seed)
    {
        var data = Data.Random(seed.Get % 100_000, seed.Get);
        var chunks = Small.Split(data).ToList();
        return chunks.SkipLast(1).All(c => c.Length >= 256 && c.Length <= 8192)
               && chunks.TakeLast(1).All(c => c.Length > 0 && c.Length <= 8192);
    }

    [Property(MaxTest = 50)]
    public bool Reading_from_a_stream_cuts_where_the_buffer_does(PositiveInt seed, PositiveInt readSize)
    {
        var data = Data.Random(seed.Get % 60_000, seed.Get);
        var expected = Small.Split(data).Select(c => c.ToArray()).ToList();
        using var stream = new TrickleStream(data, 1 + (readSize.Get % 5000));
        using var chunker = new StreamChunker(stream, Small);
        var actual = new List<byte[]>();
        while (true)
        {
            var chunk = chunker.NextAsync(CancellationToken.None).AsTask().GetAwaiter().GetResult();
            if (chunk.IsEmpty)
            {
                break;
            }

            actual.Add(chunk.ToArray());
        }

        return actual.Count == expected.Count && actual.Zip(expected).All(p => p.First.AsSpan().SequenceEqual(p.Second));
    }

    [Fact]
    public void Average_size_is_near_the_target()
    {
        var cdc = new FastCdc(ChunkerOptions.Default);
        var data = Data.Random(16 * 1024 * 1024, 7);
        var chunks = cdc.Split(data).ToList();
        var average = data.Length / chunks.Count;
        Assert.InRange(average, 12 * 1024, 28 * 1024);
    }

    [Fact]
    public void An_insertion_only_changes_the_chunks_around_it()
    {
        var cdc = new FastCdc(ChunkerOptions.Default);
        var original = Data.Random(4 * 1024 * 1024, 11);
        var edited = original.Take(1_000_000).Concat("inserted bytes"u8.ToArray()).Concat(original.Skip(1_000_000))
            .ToArray();
        var before = cdc.Split(original).Select(c => ContentId.Compute(c.Span)).ToHashSet();
        var after = cdc.Split(edited).Select(c => ContentId.Compute(c.Span)).ToList();
        var changed = after.Count(id => !before.Contains(id));
        Assert.InRange(changed, 1, 3);
    }

    [Fact]
    public void Gear_table_is_fixed()
    {
        // The cut points of a known input pin the gear table and the masks: a change breaks deduplication against
        // existing vaults, so it must be deliberate (docs/storage-format.md).
        var cuts = Small.Split(Data.Random(20_000, 1)).Select(c => c.Length).ToArray();
        Assert.Equal(20_000, cuts.Sum());
        Assert.Equal(cuts, Small.Split(Data.Random(20_000, 1)).Select(c => c.Length).ToArray());
        Assert.Equal([1103, 1075, 1198, 1230, 918, 2132, 1563, 2085], cuts.Take(8));
    }

    [Theory]
    [InlineData(32, 1024, 8192)]
    [InlineData(256, 1000, 8192)]
    [InlineData(256, 1024, 1024)]
    [InlineData(2048, 1024, 8192)]
    public void Invalid_sizes_are_rejected(int min, int average, int max) =>
        Assert.Throws<ArgumentException>(() => new FastCdc(new ChunkerOptions(min, average, max)));

    /// <summary>A stream that returns at most N bytes per read, like a pipe or a slow disk.</summary>
    private sealed class TrickleStream(byte[] data, int step) : MemoryStream(data)
    {
        public override int Read(byte[] buffer, int offset, int count) => base.Read(buffer, offset, Math.Min(count, step));

        public override int Read(Span<byte> buffer) => base.Read(buffer[..Math.Min(buffer.Length, step)]);

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            base.ReadAsync(buffer[..Math.Min(buffer.Length, step)], cancellationToken);
    }
}
