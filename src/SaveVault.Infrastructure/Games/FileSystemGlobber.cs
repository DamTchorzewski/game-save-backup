using System.Buffers;
using System.Text;
using System.Text.RegularExpressions;

using SaveVault.Application.Games;

namespace SaveVault.Infrastructure.Games;

/// <summary>
/// Expands manifest patterns on the real file system: <c>*</c> and <c>?</c> inside one segment, <c>[abc]</c> and
/// <c>[!abc]</c> classes, <c>**</c> for any depth. Matching ignores case on every OS, as save folders created by
/// Windows games inside Wine prefixes do not keep one spelling, and results carry the names as they are on disk.
/// <para>
/// A scan expands tens of thousands of patterns that share a few folders (Documents, AppData, ~/.local/share), so each
/// folder is listed once and the listing is reused for <see cref="ListingLifetime"/>; a scan of the whole manifest
/// then costs about one directory read per distinct folder.
/// </para>
/// </summary>
public sealed class FileSystemGlobber(TimeProvider? time = null) : IPathGlobber
{
    public static readonly TimeSpan ListingLifetime = TimeSpan.FromSeconds(30);

    private const int MaxMatches = 10_000;
    private const int MaxCachedFolders = 50_000;

    private static readonly SearchValues<char> InvalidNameChars =
        SearchValues.Create([.. Path.GetInvalidFileNameChars(), .. OperatingSystem.IsWindows() ? ":" : ""]);

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly Dictionary<string, Listing> _listings = new(StringComparer.Ordinal);
    private readonly Lock _lock = new();

    public IReadOnlyList<GlobMatch> Expand(string pattern)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        var segments = PathText.Normalize(pattern).Split('/');
        string start;
        if (segments[0].Length == 0)
        {
            start = "/";
        }
        else if (segments[0].Length == 2 && segments[0][1] == ':' && char.IsAsciiLetter(segments[0][0]))
        {
            start = char.ToUpperInvariant(segments[0][0]) + ":/";
        }
        else
        {
            return [];
        }

        var current = new List<GlobMatch> { new(start, IsDirectory: true) };
        for (var i = 1; i < segments.Length && current.Count > 0; i++)
        {
            var segment = Segment.Parse(segments[i]);
            var next = new List<GlobMatch>();
            foreach (var match in current)
            {
                if (match.IsDirectory)
                {
                    Step(match.Path, segment, next);
                }

                if (next.Count > MaxMatches)
                {
                    break;
                }
            }

            current = [.. next.DistinctBy(m => m.Path, StringComparer.Ordinal)];
        }

        return [.. current.Where(m => m.Path != start)];
    }

    private void Step(string directory, Segment segment, List<GlobMatch> next)
    {
        if (segment.IsEmpty)
        {
            next.Add(new GlobMatch(directory, IsDirectory: true));
            return;
        }

        if (segment.IsRecursive)
        {
            next.Add(new GlobMatch(directory, IsDirectory: true));
            foreach (var sub in Safe(() => Directory.EnumerateDirectories(directory, "*",
                         new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true })))
            {
                next.Add(new GlobMatch(PathText.Normalize(sub), IsDirectory: true));
            }

            return;
        }

        var listing = List(directory);
        if (segment.Literal is { } literal)
        {
            // A name this OS cannot have ("C:" in the middle of a path on Windows) matches nothing.
            if (literal.AsSpan().IndexOfAny(InvalidNameChars) < 0
                && listing.ByName.TryGetValue(literal, out var entries))
            {
                next.AddRange(entries.Select(e => new GlobMatch(PathText.Join(directory, e.Name), e.IsDirectory)));
            }

            return;
        }

        foreach (var entries in listing.ByName.Values)
        {
            foreach (var entry in entries)
            {
                if (segment.Matches(entry.Name))
                {
                    next.Add(new GlobMatch(PathText.Join(directory, entry.Name), entry.IsDirectory));
                }
            }
        }
    }

    /// <summary>The entries of a folder by name without case (Linux may hold two spellings of one name).</summary>
    private Listing List(string directory)
    {
        var now = _time.GetTimestamp();
        lock (_lock)
        {
            if (_listings.TryGetValue(directory, out var cached)
                && _time.GetElapsedTime(cached.Read, now) < ListingLifetime)
            {
                return cached;
            }
        }

        var byName = new Dictionary<string, List<Entry>>(StringComparer.OrdinalIgnoreCase);
        foreach (var info in Safe(() => new DirectoryInfo(directory).EnumerateFileSystemInfos("*",
                     new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = 0 })))
        {
            if (!byName.TryGetValue(info.Name, out var list))
            {
                byName[info.Name] = list = [];
            }

            list.Add(new Entry(info.Name, info is DirectoryInfo));
        }

        var listing = new Listing(now, byName);
        lock (_lock)
        {
            if (_listings.Count >= MaxCachedFolders)
            {
                _listings.Clear();
            }

            _listings[directory] = listing;
        }

        return listing;
    }

    private static List<T> Safe<T>(Func<IEnumerable<T>> entries)
    {
        try
        {
            return [.. entries()];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
                                       or System.Security.SecurityException)
        {
            return [];
        }
    }

    private sealed record Entry(string Name, bool IsDirectory);

    private sealed record Listing(long Read, Dictionary<string, List<Entry>> ByName);

    /// <summary>One path segment of a pattern: literal text, <c>**</c>, or a wildcard compiled to a regex.</summary>
    internal sealed class Segment
    {
        private readonly Regex? _regex;

        private Segment(string? literal, Regex? regex, bool recursive, bool empty)
        {
            Literal = literal;
            _regex = regex;
            IsRecursive = recursive;
            IsEmpty = empty;
        }

        public string? Literal { get; }

        public bool IsRecursive { get; }

        public bool IsEmpty { get; }

        public bool Matches(string name) => _regex?.IsMatch(name) ?? string.Equals(name, Literal,
            StringComparison.OrdinalIgnoreCase);

        public static Segment Parse(string text)
        {
            if (text.Length == 0 || text == ".")
            {
                return new Segment(null, null, recursive: false, empty: true);
            }

            if (text == "**")
            {
                return new Segment(null, null, recursive: true, empty: false);
            }

            var literal = new StringBuilder();
            var regex = new StringBuilder("^");
            var isLiteral = true;
            for (var i = 0; i < text.Length; i++)
            {
                var c = text[i];
                switch (c)
                {
                    case '*':
                        isLiteral = false;
                        regex.Append(".*");
                        break;
                    case '?':
                        isLiteral = false;
                        regex.Append('.');
                        break;
                    case '[' when text.IndexOf(']', i + 2) is var close and > 0:
                        var body = text[(i + 1)..close];
                        if (body.Length == 1)
                        {
                            literal.Append(body[0]);
                            regex.Append(Regex.Escape(body));
                        }
                        else
                        {
                            isLiteral = false;
                            var negate = body[0] == '!';
                            var chars = negate ? body[1..] : body;
                            regex.Append('[').Append(negate ? "^" : "")
                                .Append(chars.Replace("\\", "\\\\", StringComparison.Ordinal)
                                    .Replace("[", "\\[", StringComparison.Ordinal)
                                    .Replace("^", "\\^", StringComparison.Ordinal))
                                .Append(']');
                        }

                        i = close;
                        break;
                    default:
                        literal.Append(c);
                        regex.Append(Regex.Escape(c.ToString()));
                        break;
                }
            }

            return isLiteral
                ? new Segment(literal.ToString(), null, recursive: false, empty: false)
                : new Segment(null, new Regex(regex.Append('$').ToString(),
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)), false, false);
        }
    }
}
