namespace SaveVault.Storage.Tests;

public sealed class ContentIdTests
{
    [Fact]
    public void Compute_is_blake3_of_the_input()
    {
        // BLAKE3 of the empty input, from the reference test vectors.
        Assert.Equal("af1349b9f5f9a1a6a0404dea36dcc9499bcb25c9adc112b7cc9a93cae41f3262",
            ContentId.Compute([]).ToString());
    }

    [Fact]
    public void Hex_round_trips()
    {
        var id = ContentId.Compute("save"u8);
        Assert.Equal(id, ContentId.Parse(id.ToString()));
        Assert.Equal(id, ContentId.FromBytes(id.ToBytes()));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("zz49b9f5f9a1a6a0404dea36dcc9499bcb25c9adc112b7cc9a93cae41f3262af")]
    public void TryParse_rejects_what_is_not_an_id(string? text) => Assert.False(ContentId.TryParse(text, out _));

    [Fact]
    public void Order_follows_the_bytes()
    {
        var low = ContentId.Parse(new string('0', 63) + "1");
        var high = ContentId.Parse("1" + new string('0', 63));
        Assert.True(low < high);
        Assert.True(high.CompareTo(low) > 0);
    }
}
