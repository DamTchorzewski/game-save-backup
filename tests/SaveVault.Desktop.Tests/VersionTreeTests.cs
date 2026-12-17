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

    [Fact]
    public void One_profile_is_one_straight_lane()
    {
        var rows = VersionTree.Layout([Snap("c", 3), Snap("b", 2), Snap("a", 1)]);

        Assert.All(rows, r => Assert.Equal((0, 1), (r.Lane, r.Lanes)));
        Assert.Equal([false, true, true], rows.Select(r => r.Up));
        Assert.Equal([true, true, false], rows.Select(r => r.Down));
        Assert.All(rows, r => Assert.Empty(r.Forks));
    }

    [Fact]
    public void A_fork_gets_its_own_lane_drawn_from_the_snapshot_it_started_at()
    {
        // Newest first: Hardcore forked from b, Main went on with d.
        var rows = VersionTree.Layout(
        [
            Snap("h2", 6, "Hardcore"),
            Snap("d", 5),
            Snap("h1", 4, "Hardcore", forkOf: "b"),
            Snap("c", 3),
            Snap("b", 2),
            Snap("a", 1),
        ]);

        Assert.All(rows, r => Assert.Equal(2, r.Lanes));
        Assert.Equal([1, 0, 1, 0, 0, 0], rows.Select(r => r.Lane));
        Assert.NotEqual(rows[0].Colour, rows[1].Colour);

        // Hardcore's line runs down past c to b, where its curve leaves Main's lane.
        Assert.True(rows[2].Down);
        Assert.Contains(new TreeLine(1, rows[0].Colour), rows[3].Through);
        Assert.Equal([new TreeLine(1, rows[0].Colour)], rows[4].Forks);
        Assert.Empty(rows[5].Through);

        // Main's lane passes the Hardcore rows.
        Assert.Contains(rows[2].Through, l => l.Lane == 0);
        Assert.Empty(rows[0].Through);
    }

    [Fact]
    public void A_lane_is_reused_once_a_profile_has_ended()
    {
        var rows = VersionTree.Layout(
        [
            Snap("y1", 6, "B", forkOf: "c"),
            Snap("c", 5),
            Snap("x1", 4, "A", forkOf: "a"),
            Snap("b", 3),
            Snap("a", 2),
        ]);

        Assert.Equal(2, rows[0].Lanes);
        Assert.Equal(1, rows[0].Lane);
        Assert.Equal(1, rows[2].Lane);
    }

    [Fact]
    public void A_fork_whose_parent_is_gone_starts_as_its_own_line()
    {
        var rows = VersionTree.Layout([Snap("h1", 4, "Hardcore", forkOf: "pruned"), Snap("a", 1)]);

        Assert.False(rows[0].Down);
        Assert.All(rows, r => Assert.Empty(r.Forks));
    }

    [Fact]
    public void An_empty_history_has_no_rows() => Assert.Empty(VersionTree.Layout([]));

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
