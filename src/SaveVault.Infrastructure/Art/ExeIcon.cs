using System.Buffers.Binary;

namespace SaveVault.Infrastructure.Art;

/// <summary>
/// The icon of a Windows executable, read from its resources (PE format) on any OS, so a Proton game on Linux gets its
/// icon too. Only the largest image of the first icon group is taken, as an <c>.ico</c> (or PNG) file's bytes.
/// </summary>
public static class ExeIcon
{
    private const int GroupIcon = 14;
    private const int Icon = 3;
    private const int MaxFileBytes = 512 * 1024 * 1024;

    /// <summary>The icon's bytes: a PNG, or a one-image ICO; null when the file has no icon or is not a PE file.</summary>
    public static byte[]? Extract(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length is < 64 or > MaxFileBytes)
            {
                return null;
            }

            return Extract((ReadOnlySpan<byte>)File.ReadAllBytes(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static byte[]? Extract(ReadOnlySpan<byte> pe)
    {
        try
        {
            return Read(pe.ToArray());
        }
        catch (Exception ex) when (ex is ArgumentOutOfRangeException or IndexOutOfRangeException or OverflowException)
        {
            // A truncated or odd file: no icon rather than an error.
            return null;
        }
    }

    private static byte[]? Read(byte[] pe)
    {
        if (pe.Length < 64 || pe[0] != 'M' || pe[1] != 'Z')
        {
            return null;
        }

        var header = (int)U32(pe, 0x3C);
        if (header <= 0 || header + 24 > pe.Length || U32(pe, header) != 0x00004550)
        {
            return null;
        }

        var sections = U16(pe, header + 6);
        var optionalSize = U16(pe, header + 20);
        var optional = header + 24;
        var magic = U16(pe, optional);
        var directories = optional + (magic == 0x20B ? 112 : 96);
        var resourceRva = U32(pe, directories + (2 * 8));
        if (resourceRva == 0)
        {
            return null;
        }

        var table = optional + optionalSize;
        var map = new List<(uint Rva, uint Size, uint Raw)>();
        for (var i = 0; i < sections; i++)
        {
            var s = table + (i * 40);
            map.Add((U32(pe, s + 12), Math.Max(U32(pe, s + 8), U32(pe, s + 16)), U32(pe, s + 20)));
        }

        int Offset(uint rva)
        {
            foreach (var (start, size, raw) in map)
            {
                if (rva >= start && rva < start + size)
                {
                    return checked((int)(rva - start + raw));
                }
            }

            throw new ArgumentOutOfRangeException(nameof(rva));
        }

        var root = Offset(resourceRva);

        // type → name → language → data
        (int Offset, int Size)? FirstData(int directory)
        {
            var count = U16(pe, directory + 12) + U16(pe, directory + 14);
            if (count == 0)
            {
                return null;
            }

            var next = U32(pe, directory + 16 + 4);
            return (next & 0x80000000) != 0
                ? FirstData(root + (int)(next & 0x7FFFFFFF))
                : (Offset(U32(pe, root + (int)next)), (int)U32(pe, root + (int)next + 4));
        }

        int? Directory(int directory, uint id)
        {
            var named = U16(pe, directory + 12);
            var ids = U16(pe, directory + 14);
            for (var i = named; i < named + ids; i++)
            {
                var entry = directory + 16 + (i * 8);
                var next = U32(pe, entry + 4);
                if (U32(pe, entry) == id && (next & 0x80000000) != 0)
                {
                    return root + (int)(next & 0x7FFFFFFF);
                }
            }

            return null;
        }

        var groups = Directory(root, GroupIcon);
        var icons = Directory(root, Icon);
        if (groups is null || icons is null || FirstData(groups.Value) is not { } group)
        {
            return null;
        }

        // GRPICONDIR: reserved, type, count; then 14-byte entries ending with the RT_ICON id.
        var entries = U16(pe, group.Offset + 4);
        var best = -1;
        var bestScore = -1L;
        for (var i = 0; i < entries; i++)
        {
            var e = group.Offset + 6 + (i * 14);
            var width = pe[e] == 0 ? 256 : pe[e];
            var bits = U16(pe, e + 6);
            var score = (width * 1000L) + bits;
            if (score > bestScore)
            {
                bestScore = score;
                best = e;
            }
        }

        if (best < 0)
        {
            return null;
        }

        var iconId = U16(pe, best + 12);
        var iconDirectory = Directory(icons.Value, iconId);
        if (iconDirectory is null || FirstData(iconDirectory.Value) is not { } image)
        {
            return null;
        }

        var data = pe.AsSpan(image.Offset, image.Size);
        if (data.Length >= 8 && data[..8].SequenceEqual("\x89PNG\r\n\x1a\n"u8))
        {
            return data.ToArray();
        }

        // A one-image ICO: ICONDIR, one ICONDIRENTRY (the group entry with an offset instead of the id), the image.
        var ico = new byte[6 + 16 + data.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(ico.AsSpan(2), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(ico.AsSpan(4), 1);
        pe.AsSpan(best, 8).CopyTo(ico.AsSpan(6));
        BinaryPrimitives.WriteUInt32LittleEndian(ico.AsSpan(14), (uint)data.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(ico.AsSpan(18), 22);
        data.CopyTo(ico.AsSpan(22));
        return ico;
    }

    /// <summary>The executable that is most likely the game: the largest one near the top of the install folder.</summary>
    public static string? FindGameExecutable(string installDir, string title)
    {
        if (!System.IO.Directory.Exists(installDir))
        {
            return null;
        }

        string[] skip = ["unins", "setup", "crash", "redist", "vc_redist", "vcredist", "dxsetup", "dotnet", "report",
            "helper", "installer", "eac", "battleye", "ue4prereq", "cefprocess", "update"];
        var words = title.ToUpperInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        try
        {
            return new DirectoryInfo(installDir)
                .EnumerateFiles("*.exe", new EnumerationOptions
                {
                    RecurseSubdirectories = true,
                    MaxRecursionDepth = 3,
                    IgnoreInaccessible = true,
                    MatchCasing = MatchCasing.CaseInsensitive,
                })
                .Where(f => !skip.Any(s => f.Name.StartsWith(s, StringComparison.OrdinalIgnoreCase)
                                           || f.Name.Contains("crash", StringComparison.OrdinalIgnoreCase)))
                .OrderByDescending(f => words.Count(w => f.Name.ToUpperInvariant().Contains(w, StringComparison.Ordinal)))
                .ThenByDescending(f => f.Length)
                .FirstOrDefault()?.FullName;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static ushort U16(ReadOnlySpan<byte> data, int offset) =>
        BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(offset, 2));

    private static uint U32(ReadOnlySpan<byte> data, int offset) =>
        BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(offset, 4));
}
