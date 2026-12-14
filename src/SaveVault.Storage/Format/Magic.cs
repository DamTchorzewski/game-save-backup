namespace SaveVault.Storage.Format;

/// <summary>The 8-byte magic numbers that open (and close) every file of the store; the last byte is the version.</summary>
internal static class Magic
{
    public static ReadOnlySpan<byte> Pack => "SVPACK\0\u0001"u8;

    public static ReadOnlySpan<byte> PackEnd => "SVPEND\0\u0001"u8;

    public static ReadOnlySpan<byte> Index => "SVINDX\0\u0001"u8;

    public static ReadOnlySpan<byte> Snapshot => "SVSNAP\0\u0001"u8;

    public const int Length = 8;

    public static void Expect(ReadOnlySpan<byte> actual, ReadOnlySpan<byte> expected, string what)
    {
        if (actual.Length < Length || !actual[..Length].SequenceEqual(expected))
        {
            throw new CorruptDataException($"{what}: unknown or damaged header.");
        }
    }
}
