using SaveVault.Domain.Games;

namespace SaveVault.Desktop.ViewModels;

/// <summary>A line of the tree in a lane, in a profile's colour.</summary>
public readonly record struct TreeLine(int Lane, int Colour);

/// <summary>
/// What the gutter of one timeline row draws: the node in its lane, its lane's line above and below, the lanes of other
/// profiles passing by, and the curves of profiles that forked from this snapshot.
/// </summary>
public sealed record TreeRow(int Lane, int Colour, int Lanes, bool Up, bool Down, IReadOnlyList<TreeLine> Through,
    IReadOnlyList<TreeLine> Forks)
{
    public static TreeRow Straight(bool up, bool down) => new(0, 0, 1, up, down, [], []);
}

/// <summary>
/// Lays a game's history out as a version tree, newest first: one lane per profile, each forked profile drawn from the
/// snapshot it started at. Lanes are reused once a profile's line has ended, so a game with many short-lived forks
/// stays narrow.
/// </summary>
public static class VersionTree
{
    /// <summary>Colours of the profiles in the order they were made: lime, cyan, green, muted.</summary>
    public const int Colours = 4;

    public static IReadOnlyList<TreeRow> Layout(IReadOnlyList<GameSnapshot> newestFirst)
    {
        ArgumentNullException.ThrowIfNull(newestFirst);
        var count = newestFirst.Count;
        if (count == 0)
        {
            return [];
        }

        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < count; i++)
        {
            index.TryAdd(newestFirst[i].Id, i);
        }

        // Each profile's span of rows: from its newest snapshot down to the snapshot it forked from (or its oldest).
        var spans = newestFirst.Select((s, i) => (s, i)).GroupBy(x => x.s.Profile, StringComparer.Ordinal)
            .Select(g =>
            {
                var top = g.Min(x => x.i);
                var oldest = g.Max(x => x.i);
                var forkRow = newestFirst[oldest].ForkOf is { } of && index.TryGetValue(of, out var parent) && parent > oldest
                    ? parent
                    : -1;
                return new Span(g.Key, top, oldest, forkRow, forkRow >= 0 ? forkRow : oldest);
            })
            .OrderByDescending(s => s.Oldest).ThenBy(s => s.Name, StringComparer.Ordinal)
            .ToList();

        // Oldest profile first gets lane 0; each next one the lowest lane free over its whole span.
        var lanes = new Dictionary<string, int>(StringComparer.Ordinal);
        var colours = new Dictionary<string, int>(StringComparer.Ordinal);
        var taken = new List<Span>();
        foreach (var span in spans)
        {
            var lane = 0;
            while (taken.Any(t => lanes[t.Name] == lane && t.Top <= span.Bottom && span.Top <= t.Bottom))
            {
                lane++;
            }

            lanes[span.Name] = lane;
            colours[span.Name] = colours.Count % Colours;
            taken.Add(span);
        }

        var width = lanes.Values.Max() + 1;
        var rows = new List<TreeRow>(count);
        for (var r = 0; r < count; r++)
        {
            var profile = newestFirst[r].Profile;
            var own = spans.First(s => s.Name == profile);
            var through = spans.Where(s => s.Name != profile && s.Top < r && r < s.Bottom)
                .Select(s => new TreeLine(lanes[s.Name], colours[s.Name])).OrderBy(l => l.Lane).ToList();
            var forks = spans.Where(s => s.ForkRow == r)
                .Select(s => new TreeLine(lanes[s.Name], colours[s.Name])).OrderBy(l => l.Lane).ToList();
            rows.Add(new TreeRow(lanes[profile], colours[profile], width, Up: r > own.Top, Down: r < own.Bottom,
                through, forks));
        }

        return rows;
    }

    private sealed record Span(string Name, int Top, int Oldest, int ForkRow, int Bottom);
}
