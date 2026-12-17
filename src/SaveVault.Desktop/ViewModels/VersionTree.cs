using SaveVault.Domain.Games;

namespace SaveVault.Desktop.ViewModels;

/// <summary>What a timeline entry's node is: a snapshot of the line on disk, a fork's heading, or a fork's snapshot.</summary>
public enum TreeNode
{
    Main,
    Fork,
    Child,
}

/// <summary>A vertical line of the tree at a depth, in a profile's colour, above and below the entry's middle.</summary>
public readonly record struct TreeLine(int Depth, int Colour, bool Up, bool Down);

/// <summary>
/// One entry of the timeline: a snapshot (<see cref="Snapshot"/>) or the heading of a fork (<see cref="Branch"/>), at a
/// depth, with every line of the tree that passes it. A heading is joined to its parent's line by a curve.
/// </summary>
public sealed record TreeEntry(GameSnapshot? Snapshot, string? Branch, int Depth, int Colour, TreeNode Node,
    IReadOnlyList<TreeLine> Lines)
{
    /// <summary>For a heading: the colour of the line it leaves.</summary>
    public int ParentColour { get; init; }

    /// <summary>For a heading: the snapshot the fork started from; null when it was forgotten.</summary>
    public GameSnapshot? Source { get; init; }
}

/// <summary>
/// Lays a game's history out as a tree, newest first. The line of the profile on disk comes first: its snapshots, then
/// the snapshots it was forked from, back to the first one. Every other run of snapshots is a fork, drawn indented
/// right above the snapshot it started from, so the tree reads from the newest save down to where each run began.
/// </summary>
public static class VersionTree
{
    /// <summary>Colours of the profiles in the order they were made: lime, cyan, green, muted.</summary>
    public const int Colours = 4;

    public static IReadOnlyList<TreeEntry> Layout(IReadOnlyList<GameSnapshot> newestFirst, string activeProfile)
    {
        ArgumentNullException.ThrowIfNull(newestFirst);
        if (newestFirst.Count == 0)
        {
            return [];
        }

        var byId = new Dictionary<string, GameSnapshot>(StringComparer.Ordinal);
        foreach (var snapshot in newestFirst)
        {
            byId.TryAdd(snapshot.Id, snapshot);
        }

        // The profiles in the order they began (oldest first) give the colours.
        var colours = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = newestFirst.Count - 1; i >= 0; i--)
        {
            colours.TryAdd(newestFirst[i].Profile, colours.Count % Colours);
        }

        // Each profile's snapshots, newest first. A snapshot's parent is the one before it in its profile, else the
        // snapshot its profile was forked from.
        var lines = newestFirst.GroupBy(s => s.Profile, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
        GameSnapshot? Parent(GameSnapshot s)
        {
            var own = lines[s.Profile];
            var i = own.IndexOf(s);
            if (i < own.Count - 1)
            {
                return own[i + 1];
            }

            return s.ForkOf is { } of && byId.TryGetValue(of, out var source) && source.Profile != s.Profile ? source : null;
        }

        var head = lines.TryGetValue(activeProfile, out var active) ? active[0] : newestFirst[0];
        var main = new List<GameSnapshot>();
        var placed = new HashSet<string>(StringComparer.Ordinal);
        for (var s = head; s is not null && placed.Add(s.Id); s = Parent(s))
        {
            main.Add(s);
        }

        // What is not on the main line: runs of a profile's snapshots, each hung on its parent.
        var branches = new List<Branch>();
        foreach (var (profile, own) in lines)
        {
            Branch? run = null;
            foreach (var s in own)
            {
                if (placed.Contains(s.Id))
                {
                    run = null;
                    continue;
                }

                if (run is null)
                {
                    run = new Branch(profile);
                    branches.Add(run);
                }

                run.Snapshots.Add(s);
            }
        }

        foreach (var branch in branches)
        {
            branch.Source = Parent(branch.Snapshots[^1]);
        }

        var hung = branches.Where(b => b.Source is not null).ToLookup(b => b.Source!.Id, StringComparer.Ordinal);
        var drafts = new List<Draft>();
        var next = 1;

        void Emit(IEnumerable<GameSnapshot> run, int depth, int line, TreeNode node)
        {
            foreach (var s in run)
            {
                foreach (var branch in hung[s.Id].OrderByDescending(b => b.Snapshots[0].Time))
                {
                    EmitBranch(branch, depth + 1, line, colours[s.Profile]);
                }

                drafts.Add(new Draft(s, null, depth, colours[s.Profile], node, line, [line]));
            }
        }

        void EmitBranch(Branch branch, int depth, int parentLine, int parentColour)
        {
            var line = next++;
            drafts.Add(new Draft(null, branch.Profile, depth, colours[branch.Profile], TreeNode.Fork, line,
                [parentLine, line])
            {
                ParentColour = parentColour,
                Source = branch.Source,
            });
            Emit(branch.Snapshots, depth, line, TreeNode.Child);
        }

        Emit(main, 0, 0, TreeNode.Main);

        // Runs whose start was forgotten come last, hung below the main line.
        foreach (var branch in branches.Where(b => b.Source is null).OrderByDescending(b => b.Snapshots[0].Time))
        {
            EmitBranch(branch, 1, 0, colours[head.Profile]);
        }

        // Each line runs from the first entry that touches it to the last.
        var spans = new Dictionary<int, Span>();
        for (var i = 0; i < drafts.Count; i++)
        {
            var draft = drafts[i];
            foreach (var line in draft.Lines)
            {
                spans[line] = spans.TryGetValue(line, out var span)
                    ? span with { Last = i }
                    : line == draft.Line
                        ? new Span(i, i, draft.Depth, draft.Colour)
                        : new Span(i, i, draft.Depth - 1, draft.ParentColour);
            }
        }

        var entries = new List<TreeEntry>(drafts.Count);
        for (var i = 0; i < drafts.Count; i++)
        {
            var draft = drafts[i];
            var through = spans.Values.Where(s => s.First <= i && i <= s.Last && s.First < s.Last)
                .Select(s => new TreeLine(s.Depth, s.Colour, Up: i > s.First, Down: i < s.Last))
                .OrderBy(l => l.Depth)
                .ToList();
            entries.Add(new TreeEntry(draft.Snapshot, draft.Branch, draft.Depth, draft.Colour, draft.Node, through)
            {
                ParentColour = draft.ParentColour,
                Source = draft.Source,
            });
        }

        return entries;
    }

    private sealed class Branch(string profile)
    {
        public string Profile { get; } = profile;

        public List<GameSnapshot> Snapshots { get; } = [];

        public GameSnapshot? Source { get; set; }
    }

    private sealed record Draft(GameSnapshot? Snapshot, string? Branch, int Depth, int Colour, TreeNode Node, int Line,
        IReadOnlyList<int> Lines)
    {
        public int ParentColour { get; init; }

        public GameSnapshot? Source { get; init; }
    }

    private readonly record struct Span(int First, int Last, int Depth, int Colour);
}
