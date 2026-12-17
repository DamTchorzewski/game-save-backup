using SaveVault.Desktop.Services;
using SaveVault.Desktop.ViewModels;
using SaveVault.Domain.Games;
using SaveVault.Infrastructure.Cloud;

namespace SaveVault.Desktop.Tests;

/// <summary>The version tree layout and the sync matrix cells, without a window.</summary>
public sealed class VersionTreeTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

    private static GameSnapshot Snap(string id, int hour, string profile = GameProfile.Default, string? forkOf = null) =>
        new(id, Start.AddHours(hour), 3, 1000, SnapshotReason.Manual, [], Profile: profile) { ForkOf = forkOf };

    private static string Describe(TreeEntry e) =>
        $"{new string(' ', e.Depth * 2)}{(e.Snapshot is { } s ? s.Id : "<" + e.Branch + ">")}";

    [Fact]
    public void One_profile_is_one_line_of_cards()
    {
        var entries = VersionTree.Layout([Snap("c", 3), Snap("b", 2), Snap("a", 1)], GameProfile.Default);

        Assert.Equal(["c", "b", "a"], entries.Select(Describe));
        Assert.All(entries, e => Assert.Equal(TreeNode.Main, e.Node));
        Assert.Equal([(false, true), (true, true), (true, false)],
            entries.Select(e => (Assert.Single(e.Lines).Up, e.Lines[0].Down)));
    }

    [Fact]
    public void A_fork_hangs_indented_above_the_snapshot_it_started_from()
    {
        // Main is on disk; Hardcore was forked from b and backed up twice.
        var entries = VersionTree.Layout(
        [
            Snap("h2", 6, "Hardcore"),
            Snap("d", 5),
            Snap("h1", 4, "Hardcore", forkOf: "b"),
            Snap("c", 3),
            Snap("b", 2),
            Snap("a", 1),
        ], GameProfile.Default);

        Assert.Equal(["d", "c", "  <Hardcore>", "  h2", "  h1", "b", "a"], entries.Select(Describe));
        Assert.Equal([TreeNode.Main, TreeNode.Main, TreeNode.Fork, TreeNode.Child, TreeNode.Child, TreeNode.Main, TreeNode.Main],
            entries.Select(e => e.Node));
        var heading = entries[2];
        Assert.Equal("b", heading.Source!.Id);
        Assert.NotEqual(heading.Colour, heading.ParentColour);

        // The main line runs past the fork; the fork's line from its heading to its last snapshot.
        Assert.Contains(entries[3].Lines, l => l is { Depth: 0, Up: true, Down: true });
        Assert.Contains(entries[3].Lines, l => l is { Depth: 1, Up: true, Down: true });
        Assert.Contains(entries[4].Lines, l => l is { Depth: 1, Up: true, Down: false });
        Assert.DoesNotContain(entries[5].Lines, l => l.Depth == 1);
    }

    [Fact]
    public void On_a_fork_the_line_reads_back_through_where_it_started_and_the_rest_is_the_fork()
    {
        var entries = VersionTree.Layout(
        [
            Snap("h2", 6, "Hardcore"),
            Snap("d", 5),
            Snap("h1", 4, "Hardcore", forkOf: "b"),
            Snap("c", 3),
            Snap("b", 2),
            Snap("a", 1),
        ], "Hardcore");

        Assert.Equal(["h2", "h1", "  <Main>", "  d", "  c", "b", "a"], entries.Select(Describe));
    }

    [Fact]
    public void A_fork_of_a_fork_is_indented_once_more()
    {
        var entries = VersionTree.Layout(
        [
            Snap("x1", 5, "Speedrun", forkOf: "h1"),
            Snap("h1", 4, "Hardcore", forkOf: "a"),
            Snap("b", 2),
            Snap("a", 1),
        ], GameProfile.Default);

        Assert.Equal(["b", "  <Hardcore>", "    <Speedrun>", "    x1", "  h1", "a"], entries.Select(Describe));
    }

    [Fact]
    public void A_fork_whose_start_was_forgotten_comes_last()
    {
        var entries = VersionTree.Layout([Snap("h1", 4, "Hardcore", forkOf: "pruned"), Snap("a", 1)], GameProfile.Default);

        Assert.Equal(["a", "  <Hardcore>", "  h1"], entries.Select(Describe));
        Assert.Null(entries[1].Source);
    }

    [Fact]
    public void An_empty_history_has_no_entries() => Assert.Empty(VersionTree.Layout([], GameProfile.Default));

    [Fact]
    public void A_cell_counts_the_snapshots_a_place_does_not_hold_yet()
    {
        GameSnapshot[] snapshots = [Snap("b", 2), Snap("a", 1)];
        var synced = new CloudStatus { LastSuccess = Start.AddHours(3), SnapshotIds = ["a", "b"] };
        var behind = synced with { SnapshotIds = ["a"] };

        Assert.Equal(SyncCell.Synced, SyncCellState.Of(snapshots, synced).Cell);
        Assert.Equal("All 2 synced", SyncCellState.Of(snapshots, synced).Text);
        Assert.Equal((SyncCell.Waiting, 1), (SyncCellState.Of(snapshots, behind).Cell, SyncCellState.Of(snapshots, behind).Missing));
        Assert.Equal(SyncCell.Failed, SyncCellState.Of(snapshots, behind with { Error = "offline" }).Cell);
        Assert.Equal(SyncCell.Never, SyncCellState.Of(snapshots, null).Cell);
        Assert.Equal(SyncCell.Empty, SyncCellState.Of([], synced).Cell);

        // A status from 1.0 lists no snapshots: what is newer than its last good sync waits.
        var old = new CloudStatus { LastSuccess = Start.AddHours(1.5) };
        Assert.Equal(1, SyncCellState.Of(snapshots, old).Missing);
    }
}
