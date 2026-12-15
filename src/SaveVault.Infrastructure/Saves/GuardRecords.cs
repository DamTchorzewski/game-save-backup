using System.Globalization;
using System.Text;

using SaveVault.Domain.Guard;

namespace SaveVault.Infrastructure.Saves;

/// <summary>
/// The guard's data in a snapshot's metadata (docs/storage-format.md): <c>guard</c> is the verdict,
/// <c>guard.findings</c> one finding per line (rule, file, message, tab-separated), <c>guard.fp</c> one fingerprint per
/// line (size, head, flags, path) for the next snapshot to be compared with. Flags: <c>1</c> or <c>0</c> (zero-filled),
/// then <c>:format</c> when the file is of a known save format, and <c>!</c> when it is broken in that format.
/// </summary>
internal static class GuardRecords
{
    public const string VerdictMeta = "guard";
    public const string FindingsMeta = "guard.findings";
    public const string FingerprintsMeta = "guard.fp";

    private const int HeadBytes = 8;
    private const int Sample = 64 * 1024;

    public static string WriteFindings(IEnumerable<GuardFinding> findings) => string.Join('\n',
        findings.Select(f => string.Join('\t', f.Rule.ToString(), f.File ?? "", Clean(f.Message))));

    public static IReadOnlyList<GuardFinding> ReadFindings(string? text) =>
    [
        .. (text ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split('\t', 3))
            .Where(p => p.Length == 3 && Enum.TryParse<GuardRule>(p[0], out _))
            .Select(p => new GuardFinding(Enum.Parse<GuardRule>(p[0]), p[1].Length == 0 ? null : p[1], p[2])),
    ];

    public static string WriteFingerprints(IEnumerable<SaveFingerprint> files) => string.Join('\n',
        files.Select(f => string.Join('\t', f.Size.ToString(CultureInfo.InvariantCulture), f.Head,
            (f.LooksZeroed ? "1" : "0") + (f.Format is null ? "" : ":" + f.Format + (f.FormatIntact ? "" : "!")),
            f.Path)));

    public static Dictionary<string, SaveFingerprint> ReadFingerprints(string? text) =>
        (text ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split('\t', 4))
            .Where(p => p.Length == 4 && long.TryParse(p[0], CultureInfo.InvariantCulture, out _))
            .Select(p => new SaveFingerprint(p[3], long.Parse(p[0], CultureInfo.InvariantCulture), p[1],
                p[2].StartsWith('1'), Format(p[2]), !p[2].EndsWith('!')))
            .ToDictionary(f => f.Path, StringComparer.Ordinal);

    private static string? Format(string flags)
    {
        var colon = flags.IndexOf(':', StringComparison.Ordinal);
        return colon < 0 ? null : flags[(colon + 1)..].TrimEnd('!');
    }

    public static GuardVerdict ReadVerdict(string? text) =>
        Enum.TryParse<GuardVerdict>(text, ignoreCase: true, out var verdict) ? verdict : GuardVerdict.Unchecked;

    /// <summary>The fingerprint of a file on disk: its size, its first bytes and whether samples of it are all zero.</summary>
    public static SaveFingerprint Read(string key, string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var size = stream.Length;
        var buffer = new byte[(int)Math.Min(Sample, size)];
        stream.ReadExactly(buffer);
        var head = Convert.ToHexStringLower(buffer.AsSpan(0, Math.Min(HeadBytes, buffer.Length)));
        var zeroed = size > 0 && !buffer.AsSpan().ContainsAnyExcept((byte)0);
        if (zeroed && size > Sample)
        {
            // The middle and the end too: a header of zeros alone is not a zero-filled file.
            foreach (var offset in new[] { (size / 2) - (Sample / 2), size - Sample })
            {
                stream.Position = Math.Max(0, offset);
                stream.ReadExactly(buffer);
                zeroed &= !buffer.AsSpan().ContainsAnyExcept((byte)0);
            }
        }

        var (format, intact) = SaveFormats.Check(path, stream);
        return new SaveFingerprint(key, size, head, zeroed, format, intact);
    }

    private static string Clean(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            builder.Append(c is '\t' or '\n' or '\r' ? ' ' : c);
        }

        return builder.ToString();
    }
}
