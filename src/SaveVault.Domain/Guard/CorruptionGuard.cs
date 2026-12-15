namespace SaveVault.Domain.Guard;

/// <summary>What the Corruption Guard thinks of a snapshot.</summary>
public enum GuardVerdict
{
    /// <summary>Taken before the guard existed, or not checked.</summary>
    Unchecked,

    /// <summary>No rule found anything.</summary>
    Good,

    /// <summary>A rule found a sign of damage; the snapshot is kept but never counts as the last good one.</summary>
    Suspicious,

    /// <summary>Suspicious, then marked as good by the user.</summary>
    Accepted,
}

/// <summary>The rules of the guard.</summary>
public enum GuardRule
{
    /// <summary>The saves as a whole shrank a lot.</summary>
    SizeDrop,

    /// <summary>A file lost most of its size.</summary>
    Truncated,

    /// <summary>A file that had data is now empty.</summary>
    Emptied,

    /// <summary>A file is filled with zero bytes.</summary>
    ZeroFilled,

    /// <summary>A file that began with a text signature now begins with binary bytes.</summary>
    HeaderDamaged,

    /// <summary>Many files that were there are gone.</summary>
    FilesMissing,

    /// <summary>A file could not be read during the backup.</summary>
    Unreadable,

    /// <summary>A file of a known format (SQLite, JSON, Unreal GVAS, zip...) was intact and is broken now.</summary>
    FormatBroken,
}

/// <summary>One thing a rule found.</summary>
public sealed record GuardFinding(GuardRule Rule, string? File, string Message);

/// <summary>
/// What the guard knows of one save file: its size, its first bytes (hex), whether sampled parts of it are all zero
/// bytes, and the save format it was recognised as (null: none) with whether the file is intact in that format.
/// <see cref="Path"/> is unique within a snapshot.
/// </summary>
public sealed record SaveFingerprint(string Path, long Size, string Head, bool LooksZeroed, string? Format = null,
    bool FormatIntact = true);

/// <summary>The thresholds of the rules; the defaults suit typical save files.</summary>
public sealed record GuardOptions
{
    public static GuardOptions Default { get; } = new();

    public bool Enabled { get; init; } = true;

    /// <summary>Flag when the total size falls by more than this share of the last good snapshot.</summary>
    public double SizeDropShare { get; init; } = 0.5;

    /// <summary>Flag a file that loses more than this share of its size.</summary>
    public double FileShrinkShare { get; init; } = 0.8;

    /// <summary>Files smaller than this are not judged by size (small files legitimately change a lot).</summary>
    public long MinimumSize { get; init; } = 4096;

    /// <summary>Flag when more than this share of the last good snapshot's files is missing.</summary>
    public double MissingShare { get; init; } = 0.5;
}

/// <summary>
/// The rules that decide whether a new snapshot looks damaged, compared with the last good one. Pure: no files, no
/// clock; the same input always gives the same findings, in a stable order.
/// </summary>
public static class CorruptionGuard
{
    public static GuardVerdict VerdictOf(IReadOnlyCollection<GuardFinding> findings)
    {
        ArgumentNullException.ThrowIfNull(findings);
        return findings.Count == 0 ? GuardVerdict.Good : GuardVerdict.Suspicious;
    }

    /// <param name="current">The files of the new snapshot.</param>
    /// <param name="baseline">The files of the last good snapshot, or null when there is none.</param>
    /// <param name="options">The thresholds; <see cref="GuardOptions.Default"/> when null.</param>
    /// <param name="unreadable">Files the backup could not read.</param>
    public static IReadOnlyList<GuardFinding> Evaluate(IReadOnlyList<SaveFingerprint> current,
        IReadOnlyList<SaveFingerprint>? baseline, GuardOptions? options = null,
        IReadOnlyList<string>? unreadable = null)
    {
        ArgumentNullException.ThrowIfNull(current);
        options ??= GuardOptions.Default;
        var findings = new List<GuardFinding>();
        if (!options.Enabled)
        {
            return findings;
        }

        foreach (var path in (unreadable ?? []).Order(StringComparer.Ordinal))
        {
            findings.Add(new GuardFinding(GuardRule.Unreadable, path, "could not be read during the backup"));
        }

        var before = (baseline ?? []).ToDictionary(f => f.Path, StringComparer.Ordinal);
        foreach (var file in current.OrderBy(f => f.Path, StringComparer.Ordinal))
        {
            before.TryGetValue(file.Path, out var old);
            if (file.Size > 0 && file.LooksZeroed && old is not { LooksZeroed: true })
            {
                findings.Add(new GuardFinding(GuardRule.ZeroFilled, file.Path, "is filled with zero bytes"));
                continue;
            }

            if (old is null)
            {
                continue;
            }

            if (file.Size == 0 && old.Size > 0)
            {
                findings.Add(new GuardFinding(GuardRule.Emptied, file.Path, $"is empty, it had {old.Size} bytes"));
            }
            else if (old.Size >= options.MinimumSize && file.Size < old.Size * (1 - options.FileShrinkShare))
            {
                findings.Add(new GuardFinding(GuardRule.Truncated, file.Path,
                    $"shrank from {old.Size} to {file.Size} bytes"));
            }

            // A format check is strict, so it counts only when the same file passed it last time.
            if (file.Size > 0 && file.Format is { } format && !file.FormatIntact
                && old is { FormatIntact: true } && old.Format == format)
            {
                findings.Add(new GuardFinding(GuardRule.FormatBroken, file.Path,
                    $"is no longer a complete {Describe(format)} file"));
            }

            // Independent of the size rules, so a looser threshold can only remove findings, never swap them.
            if (IsTextSignature(old.Head) && file.Head.Length >= 8 && !IsTextSignature(file.Head))
            {
                findings.Add(new GuardFinding(GuardRule.HeaderDamaged, file.Path,
                    "began with a text signature and now begins with binary bytes"));
            }
        }

        if (baseline is { Count: > 0 })
        {
            var oldTotal = baseline.Sum(f => f.Size);
            var newTotal = current.Sum(f => f.Size);
            if (oldTotal >= options.MinimumSize && newTotal < oldTotal * (1 - options.SizeDropShare))
            {
                findings.Add(new GuardFinding(GuardRule.SizeDrop, null,
                    $"the saves shrank from {oldTotal} to {newTotal} bytes"));
            }

            var paths = current.Select(f => f.Path).ToHashSet(StringComparer.Ordinal);
            var missing = baseline.Count(f => !paths.Contains(f.Path));
            if (baseline.Count >= 2 && missing > baseline.Count * options.MissingShare)
            {
                findings.Add(new GuardFinding(GuardRule.FilesMissing, null,
                    $"{missing} of {baseline.Count} files are gone"));
            }
        }

        return findings;
    }

    private static string Describe(string format) => format switch
    {
        "gvas" => "Unreal Engine save",
        "sqlite" => "SQLite",
        "json" => "JSON",
        "xml" => "XML",
        "zip" => "zip",
        "gzip" => "gzip",
        "png" => "PNG",
        _ => format,
    };

    /// <summary>The first four bytes (eight hex digits) are printable ASCII: "GVAS", "SQLi", "{\n  ", "[Gam".</summary>
    internal static bool IsTextSignature(string head)
    {
        if (head.Length < 8)
        {
            return false;
        }

        for (var i = 0; i < 8; i += 2)
        {
            var value = Convert.ToByte(head.Substring(i, 2), 16);
            if (value is < 0x09 or > 0x7E || (value is > 0x0D and < 0x20))
            {
                return false;
            }
        }

        return true;
    }
}
